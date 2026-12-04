using Api.Extensions;
using Application.Abstractions.Services.Forum.Contracts;
using Application.DTO.Forum;
using Infrastructure.Core.Controllers.Public;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Security.Auth.Admin.Constants;

namespace Api.Controllers;

/// <summary>
/// Публичный форум (CB-17). Читают и пишут все вошедшие; скрывают и удаляют преподаватель,
/// администратор и суперадмин. Личная переписка <c>api/v1/questions</c> остаётся отдельной
/// </summary>
[ApiController]
[Authorize(Roles = AuthRoleNames.Student + "," + AuthRoleNames.Teacher + "," + AuthRoleNames.AdminOrSuperAdmin)]
[Route("api/v1/forum")]
public sealed class ForumController : PublicController
{
    private const string Moderators = AuthRoleNames.Teacher + "," + AuthRoleNames.AdminOrSuperAdmin;

    private readonly IForumService _service;

    /// <summary>
    /// Контроллер форума
    /// </summary>
    public ForumController(IForumService service)
    {
        _service = service;
    }

    /// <summary>Темы: поиск по заголовку, фильтр по лабораторной, «мои», решённые/открытые</summary>
    [HttpGet("topics")]
    public async Task<IActionResult> GetTopics([FromQuery] GetForumTopicsRequest request, CancellationToken ct)
        => Ok(await _service.GetTopicsAsync(request, ct));

    /// <summary>Создать тему</summary>
    [HttpPost("topics")]
    [EnableRateLimiting(ForumRateLimit.TopicPolicy)]
    public async Task<IActionResult> CreateTopic([FromBody] CreateForumTopicRequest request, CancellationToken ct)
        => Ok(await _service.CreateTopicAsync(request, ct));

    /// <summary>Тема с правами текущего пользователя</summary>
    [HttpGet("topics/{topicId:guid}")]
    public async Task<IActionResult> GetTopic(Guid topicId, CancellationToken ct)
        => Ok(await _service.GetTopicAsync(topicId, ct));

    /// <summary>Ответы темы по порядку</summary>
    [HttpGet("topics/{topicId:guid}/replies")]
    public async Task<IActionResult> GetReplies(Guid topicId, [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        CancellationToken ct = default)
        => Ok(await _service.GetRepliesAsync(topicId, page, pageSize, ct));

    /// <summary>Ответить в теме</summary>
    [HttpPost("topics/{topicId:guid}/replies")]
    [EnableRateLimiting(ForumRateLimit.ReplyPolicy)]
    public async Task<IActionResult> CreateReply(Guid topicId, [FromBody] CreateForumReplyRequest request, CancellationToken ct)
        => Ok(await _service.CreateReplyAsync(topicId, request, ct));

    /// <summary>Отметить ответ-решение или снять отметку (автор темы, преподаватель)</summary>
    [HttpPut("topics/{topicId:guid}/accepted-reply")]
    public async Task<IActionResult> AcceptReply(Guid topicId, [FromBody] AcceptForumReplyRequest request, CancellationToken ct)
    {
        await _service.AcceptReplyAsync(topicId, request, ct);
        return NoContent();
    }

    /// <summary>Скрыть или вернуть тему</summary>
    [HttpPut("topics/{topicId:guid}/hidden")]
    [Authorize(Roles = Moderators)]
    public async Task<IActionResult> SetTopicHidden(Guid topicId, [FromBody] SetForumHiddenRequest request, CancellationToken ct)
    {
        await _service.SetTopicHiddenAsync(topicId, request, ct);
        return NoContent();
    }

    /// <summary>Удалить тему (мягко, остаётся в БД для аудита)</summary>
    [HttpDelete("topics/{topicId:guid}")]
    [Authorize(Roles = Moderators)]
    public async Task<IActionResult> DeleteTopic(Guid topicId, CancellationToken ct)
    {
        await _service.DeleteTopicAsync(topicId, ct);
        return NoContent();
    }

    /// <summary>Скрыть или вернуть ответ</summary>
    [HttpPut("replies/{replyId:guid}/hidden")]
    [Authorize(Roles = Moderators)]
    public async Task<IActionResult> SetReplyHidden(Guid replyId, [FromBody] SetForumHiddenRequest request, CancellationToken ct)
    {
        await _service.SetReplyHiddenAsync(replyId, request, ct);
        return NoContent();
    }

    /// <summary>Удалить ответ (мягко)</summary>
    [HttpDelete("replies/{replyId:guid}")]
    [Authorize(Roles = Moderators)]
    public async Task<IActionResult> DeleteReply(Guid replyId, CancellationToken ct)
    {
        await _service.DeleteReplyAsync(replyId, ct);
        return NoContent();
    }

    /// <summary>Лабораторные, к которым можно привязать тему (и по которым фильтровать)</summary>
    [HttpGet("laboratories")]
    public async Task<IActionResult> GetLaboratories(CancellationToken ct)
        => Ok(await _service.GetLaboratoryOptionsAsync(ct));
}
