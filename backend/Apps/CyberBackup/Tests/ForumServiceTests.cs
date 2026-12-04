using Application.Abstractions.Services.Forum;
using Application.DTO.Forum;
using Domain.User.Enums;
using Infrastructure.Exceptions;
using Microsoft.Extensions.Logging;
using Tests.Support;

namespace Tests;

/// <summary>
/// CB-17: правила текста, лимиты и разбор ответов хранилища в сервисе форума
/// </summary>
public sealed class ForumServiceTests
{
    private readonly FakeForumRepository _repository = new();
    private readonly FixedJwtService _jwt = new();
    private readonly RecordingPushService _push = new();
    private readonly ListLogger<ForumService> _logger = new();

    private ForumService Service() => new(_repository, _jwt, _push, TimeProvider.System, _logger);

    [Theory]
    [InlineData("  Как  поднять\nстенд?\t ", "Как поднять стенд?")]
    [InlineData("Флаг\u0007 не\u0000 принимается", "Флаг не принимается")]
    public async Task Topic_title_is_trimmed_to_one_clean_line(string raw, string expected)
    {
        await Service().CreateTopicAsync(new CreateForumTopicRequest { Title = raw, Body = "Текст\r\nвторая строка" }, default);

        var created = Assert.Single(_repository.CreatedTopics);
        Assert.Equal(expected, created.Request.Title);
        Assert.Equal("Текст\nвторая строка", created.Request.Body);
    }

    [Theory]
    [InlineData("ab", "Текст")]
    [InlineData("Нормальный заголовок", "   ")]
    [InlineData("Нормальный заголовок", null)]
    public async Task Too_short_title_or_empty_body_is_rejected(string title, string? body)
    {
        var error = await Assert.ThrowsAsync<BusinessException>(() =>
            Service().CreateTopicAsync(new CreateForumTopicRequest { Title = title, Body = body! }, default));

        Assert.Equal(ErrorCodes.ForumInvalid, error.Code);
        Assert.Empty(_repository.CreatedTopics);
    }

    [Fact]
    public async Task Length_limits_are_inclusive()
    {
        var service = Service();
        await service.CreateTopicAsync(new CreateForumTopicRequest
        {
            Title = new string('з', ForumTextRules.TitleMaxLength),
            Body = new string('т', ForumTextRules.BodyMaxLength)
        }, default);

        await Assert.ThrowsAsync<BusinessException>(() => service.CreateTopicAsync(new CreateForumTopicRequest
        {
            Title = new string('з', ForumTextRules.TitleMaxLength + 1), Body = "x"
        }, default));
        await Assert.ThrowsAsync<BusinessException>(() => service.CreateReplyAsync(Guid.NewGuid(),
            new CreateForumReplyRequest { Body = new string('т', ForumTextRules.BodyMaxLength + 1) }, default));
        Assert.Single(_repository.CreatedTopics);
    }

    [Theory]
    [InlineData("Мой флаг NEO{s3cr3t_value} не подходит")]
    [InlineData("flag{abc}")]
    public async Task Flag_in_a_topic_is_rejected_because_everybody_sees_it(string body)
    {
        var error = await Assert.ThrowsAsync<BusinessException>(() =>
            Service().CreateTopicAsync(new CreateForumTopicRequest { Title = "Вопрос по стенду", Body = body }, default));

        Assert.Equal(ErrorCodes.ForumInvalid, error.Code);
    }

    [Fact]
    public async Task Reply_with_a_flag_is_forced_under_a_spoiler()
    {
        var service = Service();
        await service.CreateReplyAsync(Guid.NewGuid(), new CreateForumReplyRequest { Body = "Попробуй NEO{abcdef}" }, default);
        await service.CreateReplyAsync(Guid.NewGuid(), new CreateForumReplyRequest { Body = "Проверь порт 8080" }, default);

        Assert.True(_repository.CreatedReplies[0].Request.IsSpoiler);
        Assert.False(_repository.CreatedReplies[1].Request.IsSpoiler);
    }

    [Fact]
    public async Task Linking_an_unavailable_laboratory_is_refused_without_revealing_it()
    {
        _repository.LaboratoryAccessible = false;

        var error = await Assert.ThrowsAsync<BusinessException>(() => Service().CreateTopicAsync(
            new CreateForumTopicRequest { Title = "Вопрос по работе", Body = "Текст", LaboratoryId = Guid.NewGuid() }, default));

        Assert.Equal(ErrorCodes.ForumLaboratoryInvalid, error.Code);
    }

    [Fact]
    public async Task Viewer_comes_from_the_token_not_from_the_request()
    {
        _jwt.Role = UserRole.SuperAdmin;
        await Service().CreateTopicAsync(new CreateForumTopicRequest { Title = "Объявление", Body = "Текст" }, default);

        var viewer = _repository.CreatedTopics.Single().Viewer;
        Assert.Equal(_jwt.UserId, viewer.UserId);
        Assert.True(viewer is { IsAdmin: true, IsModerator: true, IsTeacher: false });
    }

    [Theory]
    [InlineData("100%_done\\", "%100\\%\\_done\\\\%")]
    [InlineData("   ", null)]
    public async Task Search_is_escaped_for_ilike(string search, string? pattern)
    {
        await Service().GetTopicsAsync(new GetForumTopicsRequest { Search = search, Page = -3, PageSize = 1000 }, default);

        var query = _repository.LastTopicsQuery!.Value;
        Assert.Equal(pattern, query.Pattern);
        Assert.Equal(1, query.Request.Page);
        Assert.Equal(ForumTextRules.MaxPageSize, query.Request.PageSize);
    }

    [Fact]
    public async Task Overlong_search_and_unknown_status_are_rejected()
    {
        await Assert.ThrowsAsync<BusinessException>(() => Service().GetTopicsAsync(
            new GetForumTopicsRequest { Search = new string('a', ForumTextRules.SearchMaxLength + 1) }, default));
        await Assert.ThrowsAsync<BusinessException>(() => Service().GetTopicsAsync(
            new GetForumTopicsRequest { Status = (ForumTopicStatusFilter)7 }, default));
    }

    [Fact]
    public async Task Reply_notification_is_pushed_and_hub_failure_does_not_lose_the_reply()
    {
        var author = Guid.NewGuid();
        var notificationId = Guid.NewGuid();
        _repository.ReplyResult = new ForumReplyCreateResult(true, notificationId, author, "В вашей теме «X» появился новый ответ");

        await Service().CreateReplyAsync(Guid.NewGuid(), new CreateForumReplyRequest { Body = "Ответ" }, default);
        var sent = Assert.Single(_push.Sent);
        Assert.Equal(author, sent.UserId);
        Assert.Equal(notificationId, sent.Message.Id);

        _push.Fail = true;
        var created = await Service().CreateReplyAsync(Guid.NewGuid(), new CreateForumReplyRequest { Body = "Ещё" }, default);
        Assert.NotEqual(Guid.Empty, created.Id);
        Assert.Contains(_logger.Entries, e => e.Level == LogLevel.Warning);
    }

    [Fact]
    public async Task Reply_to_missing_or_hidden_topic_is_not_found()
    {
        _repository.ReplyResult = new ForumReplyCreateResult(false, null, null, null);

        var error = await Assert.ThrowsAsync<BusinessException>(() =>
            Service().CreateReplyAsync(Guid.NewGuid(), new CreateForumReplyRequest { Body = "Ответ" }, default));

        Assert.Equal(ErrorCodes.ForumTopicNotFound, error.Code);
        Assert.Empty(_push.Sent);
    }

    [Theory]
    [InlineData(false, false, false, ErrorCodes.ForumTopicNotFound)]
    [InlineData(true, false, false, ErrorCodes.ForumAcceptForbidden)]
    [InlineData(true, true, false, ErrorCodes.ForumReplyNotFound)]
    public async Task Accept_outcomes_map_to_errors(bool found, bool allowed, bool updated, string code)
    {
        _repository.AcceptResult = new ForumAcceptResult(found, allowed, updated, []);

        var error = await Assert.ThrowsAsync<BusinessException>(() =>
            Service().AcceptReplyAsync(Guid.NewGuid(), new AcceptForumReplyRequest { ReplyId = Guid.NewGuid() }, default));

        Assert.Equal(code, error.Code);
    }

    [Fact]
    public async Task Accept_pushes_every_stored_notification()
    {
        var topicAuthor = Guid.NewGuid();
        var replyAuthor = Guid.NewGuid();
        _repository.AcceptResult = new ForumAcceptResult(true, true, true,
        [
            new ForumNotificationRecipient(Guid.NewGuid(), topicAuthor, "Выбрано решение", "a"),
            new ForumNotificationRecipient(Guid.NewGuid(), replyAuthor, "Ваш ответ — решение", "b")
        ]);

        await Service().AcceptReplyAsync(Guid.NewGuid(), new AcceptForumReplyRequest { ReplyId = Guid.NewGuid() }, default);

        Assert.Equal([topicAuthor, replyAuthor], _push.Sent.Select(x => x.UserId));
    }

    [Fact]
    public async Task Moderation_is_logged_by_ids_only_and_missing_target_is_not_found()
    {
        _jwt.Role = UserRole.Teacher;
        var topic = Guid.NewGuid();
        await Service().DeleteTopicAsync(topic, default);
        Assert.Contains(_logger.Entries, e => e.Message.Contains(topic.ToString()) && e.Message.Contains("delete"));

        _repository.ModerationResult = false;
        var error = await Assert.ThrowsAsync<BusinessException>(() =>
            Service().SetReplyHiddenAsync(Guid.NewGuid(), new SetForumHiddenRequest { Hidden = true }, default));
        Assert.Equal(ErrorCodes.ForumReplyNotFound, error.Code);
    }

    [Fact]
    public async Task Hidden_or_missing_topic_is_not_found()
    {
        var error = await Assert.ThrowsAsync<BusinessException>(() => Service().GetTopicAsync(Guid.NewGuid(), default));
        Assert.Equal(ErrorCodes.ForumTopicNotFound, error.Code);
        await Assert.ThrowsAsync<BusinessException>(() => Service().GetRepliesAsync(Guid.NewGuid(), 1, 20, default));
    }
}
