using Api.Tests.Support;
using Application.Abstractions.Services.Laboratories;
using Application.DTO.Laboratories;
using Application.DTO.Posts;
using Domain.Laboratories.Enums;
using Domain.Posts.Enums;
using Domain.User.Enums;
using Infrastructure.Exceptions;
using Moq;
using Xunit;

namespace Api.Tests;

/// <summary>
/// Создание и правка лабораторной преподавателем (CB-7, ТиППИ: права ролей, проверка флагов).
/// Неверная работа или чужая группа отклоняются до записи; общий флаг хранится только хэшем;
/// публикация создаёт новость и уведомляет студентов; студент открывает подсказки только своих работ.
/// </summary>
public sealed class LaboratoryAuthoringServiceTests
{
    private const string Flag = "NEO{authoring}";

    private static readonly Guid Teacher = Guid.NewGuid();
    private static readonly Guid Student = Guid.NewGuid();
    private static readonly Guid OwnGroup = Guid.NewGuid();
    private static readonly Guid ForeignGroup = Guid.NewGuid();

    private readonly LaboratoryServiceHarness _harness = new();

    public LaboratoryAuthoringServiceTests()
    {
        _harness.TeacherGroups(OwnGroup);
    }

    [Fact]
    public async Task Draft_with_a_static_flag_is_stored_with_the_flag_hash_only_and_without_announcements()
    {
        CreateLaboratoryRequest? stored = null;
        string? storedHash = null;
        _harness.Repository.Setup(x => x.CreateLaboratoryAsync(
                It.IsAny<Guid>(), It.IsAny<CreateLaboratoryRequest>(), It.IsAny<string?>(), It.IsAny<LaboratoryFlagWrite>(),
                Teacher, It.IsAny<CancellationToken>()))
            .Callback((Guid _, CreateLaboratoryRequest request, string? hash, LaboratoryFlagWrite _, Guid _, CancellationToken _) =>
            {
                stored = request;
                storedHash = hash;
            })
            .ReturnsAsync(Guid.NewGuid());

        var result = await TeacherService().CreateLaboratoryAsync(Valid() with { GroupIds = [OwnGroup] }, CancellationToken.None);

        Assert.NotEqual(Guid.Empty, result.Id);
        Assert.NotNull(stored);
        Assert.Equal(new LaboratoryFlagHashService().HashFlag(Flag), storedHash);
        Assert.NotEqual(Flag, storedHash);
        _harness.Posts.Verify(x => x.CreatePostAsync(It.IsAny<Guid>(), It.IsAny<CreatePostRequest>(), It.IsAny<CancellationToken>()),
            Times.Never);
        Assert.Empty(_harness.Notifications);
    }

    [Fact]
    public async Task Publishing_announces_the_laboratory_in_the_news_and_notifies_its_students()
    {
        var otherStudent = Guid.NewGuid();
        _harness.Repository.Setup(x => x.GetStudentIdsForLaboratoryAsync(It.IsAny<Guid>(), Teacher, It.IsAny<CancellationToken>()))
            .ReturnsAsync([Student, otherStudent]);

        await TeacherService().CreateLaboratoryAsync(
            Valid() with { IsPublished = true, ShortDescription = string.Empty, Title = "Сканирование портов" },
            CancellationToken.None);

        _harness.Posts.Verify(x => x.CreatePostAsync(
            Teacher,
            It.Is<CreatePostRequest>(post => post.Category == PostCategory.Laboratory
                                             && post.Title == "Сканирование портов"
                                             && post.Content.Contains("«Сканирование портов»")),
            It.IsAny<CancellationToken>()), Times.Once);
        Assert.Equal(new[] { Student, otherStudent }, _harness.Notifications.Select(x => x.UserId));
        Assert.Equal(new[] { Student, otherStudent }, _harness.Pushes.Select(x => x.UserId));
    }

    [Fact]
    public async Task Teacher_cannot_assign_a_laboratory_to_a_group_they_do_not_teach()
    {
        var error = await Assert.ThrowsAsync<LaboratoryException>(() => TeacherService().CreateLaboratoryAsync(
            Valid() with { GroupIds = [OwnGroup, ForeignGroup] }, CancellationToken.None));

        Assert.Equal(ErrorCodes.LaboratoryGroupsForbidden, error.Code);
        _harness.Groups.Verify(x => x.GetTeacherGroupsAsync(Teacher, false, It.IsAny<CancellationToken>()), Times.Once);
        AssertNotCreated();
    }

    [Fact]
    public async Task Administrator_group_check_covers_all_groups()
    {
        var admin = Guid.NewGuid();
        _harness.TeacherGroups(OwnGroup, ForeignGroup);

        await _harness.Create(admin, UserRole.Admin).CreateLaboratoryAsync(
            Valid() with { GroupIds = [ForeignGroup] }, CancellationToken.None);

        _harness.Groups.Verify(x => x.GetTeacherGroupsAsync(admin, true, It.IsAny<CancellationToken>()), Times.Once);
        _harness.Repository.Verify(x => x.CreateLaboratoryAsync(
            It.IsAny<Guid>(), It.IsAny<CreateLaboratoryRequest>(), It.IsAny<string?>(), It.IsAny<LaboratoryFlagWrite>(),
            admin, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData("title-empty", ErrorCodes.LaboratoryTitleRequired)]
    [InlineData("title-long", ErrorCodes.LaboratoryTitleTooLong)]
    [InlineData("short-long", ErrorCodes.LaboratoryShortDescriptionTooLong)]
    [InlineData("description-empty", ErrorCodes.LaboratoryDescriptionRequired)]
    [InlineData("difficulty", ErrorCodes.LaboratoryDifficultyInvalid)]
    [InlineData("block-empty", ErrorCodes.LaboratoryBlockRequired)]
    [InlineData("block-long", ErrorCodes.LaboratoryBlockTooLong)]
    [InlineData("points-zero", ErrorCodes.LaboratoryMaxPointsInvalid)]
    [InlineData("url", ErrorCodes.LaboratoryEnvironmentUrlInvalid)]
    [InlineData("flag-mode", ErrorCodes.LaboratoryFlagModeInvalid)]
    [InlineData("flag-missing", ErrorCodes.LaboratoryExpectedFlagRequired)]
    [InlineData("template", ErrorCodes.LaboratoryFlagTemplateInvalid)]
    [InlineData("hint-duplicate", ErrorCodes.LaboratoryHintOrderDuplicate)]
    [InlineData("hint-order", ErrorCodes.LaboratoryHintOrderInvalid)]
    [InlineData("hint-text", ErrorCodes.LaboratoryHintTextRequired)]
    [InlineData("hint-penalty", ErrorCodes.LaboratoryHintPenaltyInvalid)]
    public async Task Invalid_laboratory_is_rejected_before_anything_is_stored(string invalidCase, string expectedCode)
    {
        var error = await Assert.ThrowsAsync<LaboratoryException>(() =>
            TeacherService().CreateLaboratoryAsync(Invalid(invalidCase), CancellationToken.None));

        Assert.Equal(expectedCode, error.Code);
        AssertNotCreated();
    }

    [Fact]
    public async Task Update_of_someone_elses_laboratory_is_not_found()
    {
        _harness.Repository.Setup(x => x.GetTeacherFlagSettingsAsync(It.IsAny<Guid>(), Teacher, false, It.IsAny<CancellationToken>()))
            .ReturnsAsync((LaboratoryFlagSettings?)null);

        var error = await Assert.ThrowsAsync<LaboratoryException>(() => TeacherService().UpdateLaboratoryAsync(
            Guid.NewGuid(), Update(), CancellationToken.None));

        Assert.Equal(ErrorCodes.LaboratoryNotFound, error.Code);
        AssertNotUpdated();
    }

    [Fact]
    public async Task Switching_from_personal_to_static_flag_requires_a_static_flag()
    {
        _harness.Repository.Setup(x => x.GetTeacherFlagSettingsAsync(It.IsAny<Guid>(), Teacher, false, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LaboratoryFlagSettings(true, LaboratoryFlagMode.Personal, "NEO{%s}", "protected", HasExpectedFlag: false));

        var error = await Assert.ThrowsAsync<LaboratoryException>(() => TeacherService().UpdateLaboratoryAsync(
            Guid.NewGuid(), Update() with { ExpectedFlag = null }, CancellationToken.None));

        Assert.Equal(ErrorCodes.LaboratoryExpectedFlagRequired, error.Code);
        AssertNotUpdated();
    }

    [Fact]
    public async Task Update_without_a_new_flag_keeps_the_stored_hash()
    {
        var lab = Guid.NewGuid();
        _harness.Repository.Setup(x => x.GetTeacherFlagSettingsAsync(lab, Teacher, false, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LaboratoryFlagSettings(true, LaboratoryFlagMode.Static, null, null, HasExpectedFlag: true));

        await TeacherService().UpdateLaboratoryAsync(lab, Update() with { ExpectedFlag = "  " }, CancellationToken.None);

        _harness.Repository.Verify(x => x.UpdateLaboratoryAsync(
            lab, It.IsAny<UpdateLaboratoryRequest>(), null, false, LaboratoryFlagWrite.Static, Teacher, false,
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Update_with_a_new_flag_replaces_the_hash()
    {
        var lab = Guid.NewGuid();
        _harness.Repository.Setup(x => x.GetTeacherFlagSettingsAsync(lab, Teacher, false, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LaboratoryFlagSettings(true, LaboratoryFlagMode.Static, null, null, HasExpectedFlag: true));

        await TeacherService().UpdateLaboratoryAsync(lab, Update() with { ExpectedFlag = "NEO{new}" }, CancellationToken.None);

        _harness.Repository.Verify(x => x.UpdateLaboratoryAsync(
            lab, It.IsAny<UpdateLaboratoryRequest>(), new LaboratoryFlagHashService().HashFlag("NEO{new}"), true,
            LaboratoryFlagWrite.Static, Teacher, false, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Teacher_laboratory_card_of_someone_else_is_not_found()
    {
        _harness.Repository.Setup(x => x.GetTeacherLaboratoryDetailsAsync(It.IsAny<Guid>(), Teacher, false, It.IsAny<CancellationToken>()))
            .ReturnsAsync((GetTeacherLaboratoryDetailsResponse?)null);

        var error = await Assert.ThrowsAsync<LaboratoryException>(() =>
            TeacherService().GetTeacherLaboratoryDetailsAsync(Guid.NewGuid(), CancellationToken.None));

        Assert.Equal(ErrorCodes.LaboratoryNotFound, error.Code);
    }

    [Fact]
    public async Task Student_cannot_open_a_hint_of_a_laboratory_they_cannot_see()
    {
        var lab = Guid.NewGuid();
        _harness.Repository.Setup(x => x.CanAccessLaboratoryAsync(Student, lab, It.IsAny<CancellationToken>())).ReturnsAsync(false);

        var error = await Assert.ThrowsAsync<LaboratoryException>(() =>
            _harness.Create(Student, UserRole.Student).OpenHintAsync(lab, Guid.NewGuid(), CancellationToken.None));

        Assert.Equal(ErrorCodes.LaboratoryNotFound, error.Code);
        _harness.Repository.Verify(x => x.OpenHintAsync(
            It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Opening_an_unknown_hint_is_hint_not_found_and_a_known_one_is_returned()
    {
        var lab = Guid.NewGuid();
        var known = Guid.NewGuid();
        _harness.Repository.Setup(x => x.CanAccessLaboratoryAsync(Student, lab, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        _harness.Repository.Setup(x => x.OpenHintAsync(Student, lab, It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid _, Guid _, Guid hint, CancellationToken _) =>
                hint == known ? new OpenLaboratoryHintResponse() : null);
        var service = _harness.Create(Student, UserRole.Student);

        var error = await Assert.ThrowsAsync<LaboratoryException>(() =>
            service.OpenHintAsync(lab, Guid.NewGuid(), CancellationToken.None));
        var opened = await service.OpenHintAsync(lab, known, CancellationToken.None);

        Assert.Equal(ErrorCodes.LaboratoryHintNotFound, error.Code);
        Assert.NotNull(opened);
    }

    [Fact]
    public async Task Student_laboratory_list_is_requested_for_the_current_student_only()
    {
        _harness.Repository.Setup(x => x.GetStudentLaboratoriesAsync(Student, It.IsAny<GetLaboratoryListRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PagedResultDto<GetLaboratoryListItemDto>([], 0, 1, 20));

        await _harness.Create(Student, UserRole.Student).GetStudentLaboratoriesAsync(new GetLaboratoryListRequest(), CancellationToken.None);

        _harness.Repository.Verify(x => x.GetStudentLaboratoriesAsync(
            Student, It.IsAny<GetLaboratoryListRequest>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    private LaboratoryService TeacherService() => _harness.Create(Teacher, UserRole.Teacher);

    private static CreateLaboratoryRequest Valid() => new()
    {
        Title = "Работа",
        ShortDescription = "Кратко",
        Description = "Описание",
        Difficulty = LaboratoryDifficulty.Medium,
        Block = "Веб",
        MaxPoints = 10,
        HasFlag = true,
        ExpectedFlag = Flag,
        EnvironmentUrl = "https://stand.neolab.test/lab",
        Hints =
        [
            new LaboratoryHintInputDto { OrderNumber = 1, Text = "Посмотрите заголовки", PenaltyPoints = 1 },
            new LaboratoryHintInputDto { OrderNumber = 2, Text = "Попробуйте UNION", PenaltyPoints = 0 }
        ]
    };

    private static UpdateLaboratoryRequest Update()
    {
        var valid = Valid();

        return new UpdateLaboratoryRequest
        {
            Title = valid.Title,
            ShortDescription = valid.ShortDescription,
            Description = valid.Description,
            Difficulty = valid.Difficulty,
            Block = valid.Block,
            MaxPoints = valid.MaxPoints,
            HasFlag = true,
            FlagMode = LaboratoryFlagMode.Static,
            ExpectedFlag = valid.ExpectedFlag,
            Hints = valid.Hints
        };
    }

    private static CreateLaboratoryRequest Invalid(string invalidCase) => invalidCase switch
    {
        "title-empty" => Valid() with { Title = " " },
        "title-long" => Valid() with { Title = new string('a', 256) },
        "short-long" => Valid() with { ShortDescription = new string('a', LaboratoryService.ShortDescriptionMaxLength + 1) },
        "description-empty" => Valid() with { Description = string.Empty },
        "difficulty" => Valid() with { Difficulty = (LaboratoryDifficulty)0 },
        "block-empty" => Valid() with { Block = "  " },
        "block-long" => Valid() with { Block = new string('b', 256) },
        "points-zero" => Valid() with { MaxPoints = 0 },
        "url" => Valid() with { EnvironmentUrl = "stand without scheme" },
        "flag-mode" => Valid() with { FlagMode = (LaboratoryFlagMode)42 },
        "flag-missing" => Valid() with { ExpectedFlag = "   " },
        "template" => Valid() with { FlagMode = LaboratoryFlagMode.Personal, FlagTemplate = "no placeholder" },
        "hint-duplicate" => Valid() with
        {
            Hints = [new LaboratoryHintInputDto { OrderNumber = 1, Text = "a" }, new LaboratoryHintInputDto { OrderNumber = 1, Text = "b" }]
        },
        "hint-order" => Valid() with { Hints = [new LaboratoryHintInputDto { OrderNumber = 0, Text = "a" }] },
        "hint-text" => Valid() with { Hints = [new LaboratoryHintInputDto { OrderNumber = 1, Text = " " }] },
        "hint-penalty" => Valid() with { Hints = [new LaboratoryHintInputDto { OrderNumber = 1, Text = "a", PenaltyPoints = -1 }] },
        _ => throw new ArgumentOutOfRangeException(nameof(invalidCase), invalidCase, null)
    };

    private void AssertNotCreated()
    {
        _harness.Repository.Verify(x => x.CreateLaboratoryAsync(
            It.IsAny<Guid>(), It.IsAny<CreateLaboratoryRequest>(), It.IsAny<string?>(), It.IsAny<LaboratoryFlagWrite>(),
            It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
        _harness.Posts.Verify(x => x.CreatePostAsync(It.IsAny<Guid>(), It.IsAny<CreatePostRequest>(), It.IsAny<CancellationToken>()),
            Times.Never);
        Assert.Empty(_harness.Notifications);
    }

    private void AssertNotUpdated() =>
        _harness.Repository.Verify(x => x.UpdateLaboratoryAsync(
            It.IsAny<Guid>(), It.IsAny<UpdateLaboratoryRequest>(), It.IsAny<string?>(), It.IsAny<bool>(),
            It.IsAny<LaboratoryFlagWrite>(), It.IsAny<Guid>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
}
