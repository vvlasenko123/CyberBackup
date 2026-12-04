using System.Text.Json;
using Application.Abstractions.Services.Auth.Contracts;
using Application.Abstractions.Services.Calendar.Contracts;
using Application.Abstractions.Services.Groups.Contracts;
using Application.Abstractions.Services.Laboratories;
using Application.Abstractions.Services.Laboratories.Contracts;
using Application.DTO.Auth;
using Application.DTO.Calendar;
using Application.DTO.Groups;
using Application.DTO.Laboratories;
using Domain.Laboratories.Enums;
using Domain.User.Enums;
using Infrastructure.Exceptions;
using Microsoft.Extensions.Options;

namespace Tests;

/// <summary>
/// Правила переноса работ (CB-21) без БД: название, срок, секрет флага, отчёт массовой операции, идемпотентность
/// </summary>
public sealed class LaboratoryLifecycleServiceTests
{
    private static readonly Guid Teacher = Guid.NewGuid();
    private static readonly DateTimeOffset Now = new(2026, 12, 2, 10, 0, 0, TimeSpan.Zero);

    private readonly PersonalFlagService _keys = new(Options.Create(new PersonalFlagOptions
    {
        StandKeySecret = "AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh8=",
        SecretEncryptionKey = "ICEiIyQlJicoKSorLC0uLzAxMjM0NTY3ODk6Ozw9Pj8="
    }));

    private readonly FakeLifecycleRepository _repository = new();

    [Fact]
    public async Task Long_title_is_trimmed_to_fit_the_copy_suffix()
    {
        var source = _repository.Add(new string('Я', 255));

        var copy = await Service().CopyAsync(source.Id, new CopyLaboratoryRequest(), null, CancellationToken.None);

        Assert.Equal(255, copy.Title.Length);
        Assert.EndsWith(" (копия)", copy.Title);
    }

    [Fact]
    public async Task Keep_mode_re_encrypts_the_same_secret_for_the_copy_and_regenerate_makes_a_new_one()
    {
        var source = _repository.Add("Персональная", personalSecret: "source-secret");

        var kept = await Service().CopyAsync(source.Id, new CopyLaboratoryRequest { FlagSecret = LaboratoryCopyFlagSecret.Keep }, null, CancellationToken.None);
        var fresh = await Service().CopyAsync(source.Id, new CopyLaboratoryRequest(), null, CancellationToken.None);

        var keptItem = _repository.Committed.SelectMany(x => x.Items).Single(x => x.NewId == kept.Id);
        var freshItem = _repository.Committed.SelectMany(x => x.Items).Single(x => x.NewId == fresh.Id);
        Assert.NotEqual(source.FlagSecretProtected, keptItem.FlagSecretProtected);
        Assert.Equal("source-secret", _keys.UnprotectSecret(kept.Id, keptItem.FlagSecretProtected!));
        Assert.NotEqual("source-secret", _keys.UnprotectSecret(fresh.Id, freshItem.FlagSecretProtected!));
        // Шифр привязан к работе: секрет копии не расшифровывается как секрет источника
        Assert.Throws<LaboratoryException>(() => _keys.UnprotectSecret(source.Id, keptItem.FlagSecretProtected!));
    }

    [Fact]
    public async Task Bulk_copy_reports_per_work_errors_and_does_not_write_when_nothing_is_left()
    {
        var past = _repository.Add("С прошедшим сроком", deadline: Now.AddDays(-100));
        var personal = _repository.Add("Персональная", personalSecret: "s");

        var report = await Service(personalFlags: new PersonalFlagService(Options.Create(new PersonalFlagOptions())))
            .BulkCopyAsync(new BulkCopyLaboratoriesRequest { LaboratoryIds = [past.Id, personal.Id], ShiftDays = 10 }, null, CancellationToken.None);

        Assert.Equal(0, report.Copied);
        Assert.Equal(2, report.Failed);
        Assert.Equal(
            [ErrorCodes.LaboratoryCopyDeadlinePast, ErrorCodes.LaboratoryPersonalFlagsUnavailable],
            report.Items.Select(x => x.ErrorCode));
        Assert.Empty(_repository.Committed);
    }

    [Fact]
    public async Task Shift_moves_the_source_deadline_and_a_work_without_deadline_stays_without_one()
    {
        var dated = _repository.Add("Со сроком", deadline: Now.AddDays(-5));
        var undated = _repository.Add("Без срока");

        var report = await Service().BulkCopyAsync(
            new BulkCopyLaboratoriesRequest { LaboratoryIds = [dated.Id, undated.Id], ShiftDays = 365, PeriodLabel = " 2027 " },
            null,
            CancellationToken.None);

        Assert.Equal(2, report.Copied);
        Assert.Equal(Now.AddDays(360), report.Items.Single(x => x.SourceLaboratoryId == dated.Id).DeadlineAtUtc);
        Assert.Null(report.Items.Single(x => x.SourceLaboratoryId == undated.Id).DeadlineAtUtc);
        Assert.Equal(["Со сроком (2027)", "Без срока (2027)"], report.Items.Select(x => x.Title));
    }

    [Fact]
    public async Task Stored_answer_is_returned_for_the_same_request_and_rejected_for_another_one()
    {
        var source = _repository.Add("Работа");
        var service = Service();

        var first = await service.CopyAsync(source.Id, new CopyLaboratoryRequest(), "key-1", CancellationToken.None);
        var again = await service.CopyAsync(source.Id, new CopyLaboratoryRequest(), "key-1", CancellationToken.None);
        var other = await Assert.ThrowsAsync<LaboratoryException>(() =>
            service.CopyAsync(source.Id, new CopyLaboratoryRequest { Publish = true }, "key-1", CancellationToken.None));

        Assert.Equal(first.Id, again.Id);
        Assert.Single(_repository.Committed);
        Assert.Equal(ErrorCodes.RequestIdempotencyKeyReused, other.Code);
    }

    [Theory]
    [InlineData("")]
    [InlineData("пробел и кириллица")]
    [InlineData("0123456789012345678901234567890123456789012345678901234567890123456789")]
    public async Task Invalid_idempotency_key_is_rejected(string key)
    {
        var source = _repository.Add("Работа");

        var error = await Assert.ThrowsAsync<LaboratoryException>(() =>
            Service().CopyAsync(source.Id, new CopyLaboratoryRequest(), key, CancellationToken.None));

        Assert.Equal(ErrorCodes.RequestIdempotencyKeyInvalid, error.Code);
    }

    [Fact]
    public async Task Delete_reports_archive_when_the_work_has_student_data()
    {
        _repository.RemoveOutcome = new LaboratoryRemoveResult(LaboratoryRemoveOutcome.Archived, Now);

        var result = await Service().DeleteAsync(Guid.NewGuid(), CancellationToken.None);

        Assert.Equal(DeleteLaboratoryResponse.Archived, result.Result);
        Assert.Equal(Now, result.ArchivedAtUtc);
    }

    private LaboratoryLifecycleService Service(IPersonalFlagService? personalFlags = null) => new(
        _repository,
        new SingleTeacherGroups(),
        new StaticJwt(),
        personalFlags ?? _keys,
        new NoPush(),
        new FixedTime());

    private sealed class FakeLifecycleRepository : ILaboratoryLifecycleRepository
    {
        private readonly PersonalFlagService _keys = new(Options.Create(new PersonalFlagOptions
        {
            StandKeySecret = "AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh8=",
            SecretEncryptionKey = "ICEiIyQlJicoKSorLC0uLzAxMjM0NTY3ODk6Ozw9Pj8="
        }));

        private readonly Dictionary<string, (string Hash, string Json)> _operations = [];

        public List<LaboratoryCopySource> Sources { get; } = [];

        public List<LaboratoryCopyPlan> Committed { get; } = [];

        public LaboratoryRemoveResult RemoveOutcome { get; set; } = new(LaboratoryRemoveOutcome.Deleted, null);

        public LaboratoryCopySource Add(string title, DateTimeOffset? deadline = null, string? personalSecret = null)
        {
            var id = Guid.NewGuid();
            var source = new LaboratoryCopySource
            {
                Id = id,
                Title = title,
                DeadlineAtUtc = deadline,
                HasFlag = personalSecret is not null,
                FlagMode = personalSecret is null ? LaboratoryFlagMode.Static : LaboratoryFlagMode.Personal,
                FlagSecretProtected = personalSecret is null ? null : _keys.ProtectSecret(id, personalSecret)
            };
            Sources.Add(source);

            return source;
        }

        public Task<IReadOnlyCollection<LaboratoryCopySource>> GetCopySourcesAsync(
            IReadOnlyCollection<Guid>? laboratoryIds, string? block, int limit, Guid teacherId, bool includeAll,
            CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyCollection<LaboratoryCopySource>>(
                Sources.Where(x => laboratoryIds?.Contains(x.Id) ?? true).Take(limit).ToList());

        public Task<LaboratoryCopyReplay?> FindCopyOperationAsync(
            Guid userId, string idempotencyKey, DateTimeOffset notBeforeUtc, CancellationToken cancellationToken)
            => Task.FromResult(_operations.TryGetValue(idempotencyKey, out var stored)
                ? new LaboratoryCopyReplay(stored.Hash, stored.Json)
                : null);

        public Task<LaboratoryCopyCommitResult> CommitCopyAsync(
            LaboratoryCopyPlan plan, DateTimeOffset idempotencyNotBeforeUtc, CancellationToken cancellationToken)
        {
            Committed.Add(plan);

            if (plan.IdempotencyKey is { } key)
            {
                _operations[key] = (plan.RequestHash, plan.ResponseJson);
            }

            // Ответ должен читаться обратно тем же типом, что и при повторе
            Assert.NotNull(JsonSerializer.Deserialize<BulkCopyLaboratoriesResponse>(plan.ResponseJson));

            return Task.FromResult(new LaboratoryCopyCommitResult());
        }

        public Task<DateTimeOffset?> ArchiveAsync(Guid laboratoryId, Guid teacherId, bool includeAll, DateTimeOffset nowUtc, CancellationToken cancellationToken)
            => Task.FromResult<DateTimeOffset?>(nowUtc);

        public Task<bool> UnarchiveAsync(Guid laboratoryId, Guid teacherId, bool includeAll, DateTimeOffset nowUtc, CancellationToken cancellationToken)
            => Task.FromResult(true);

        public Task<LaboratoryRemoveResult> DeleteOrArchiveAsync(Guid laboratoryId, Guid teacherId, bool includeAll, DateTimeOffset nowUtc, CancellationToken cancellationToken)
            => Task.FromResult(RemoveOutcome);
    }

    private sealed class SingleTeacherGroups : IGroupRepository
    {
        public Task<IReadOnlyCollection<GetGroupListItemDto>> GetTeacherGroupsAsync(Guid teacherId, bool includeAll, CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyCollection<GetGroupListItemDto>>([]);

        public Task<IReadOnlyCollection<GetGroupListItemDto>> GetGroupsAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<GetGroupDetailsResponse?> GetGroupDetailsAsync(Guid groupId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<Guid> CreateGroupAsync(string name, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task RenameGroupAsync(Guid groupId, string name, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task DeleteGroupAsync(Guid groupId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyCollection<GroupMemberDto>> GetUngroupedStudentsAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<PagedResultDto<GetGroupListItemDto>> GetGroupsPageAsync(Application.DTO.PageQuery page, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<PagedResultDto<GroupMemberDto>> GetUngroupedStudentsPageAsync(Application.DTO.PageQuery page, string? likePattern, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task AddStudentToGroupAsync(Guid groupId, Guid userId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task AddStudentsToGroupAsync(Guid groupId, IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task RemoveStudentFromGroupAsync(Guid groupId, Guid userId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task AddTeacherToGroupAsync(Guid groupId, Guid userId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task AddTeachersToGroupAsync(Guid groupId, IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task RemoveTeacherFromGroupAsync(Guid groupId, Guid userId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IReadOnlyCollection<GroupLaboratoryDto>?> GetGroupLaboratoriesAsync(Guid groupId, int limit, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class StaticJwt : IJwtService
    {
        public GeneratedAccessTokenDto GenerateAccessToken(TokenUserDataDto userData) => throw new NotSupportedException();

        public CurrentTokenUserDto GetCurrentUser() => new(Teacher, UserRole.Teacher);
    }

    private sealed class NoPush : INotificationPushService
    {
        public Task SendToUserAsync(Guid userId, NotificationMessageDto notification, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class FixedTime : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
