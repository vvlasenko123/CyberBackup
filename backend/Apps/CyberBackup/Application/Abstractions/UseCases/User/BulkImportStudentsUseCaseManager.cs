using Application.Abstractions.Services.Auth;
using Application.Abstractions.Services.Auth.Contracts;
using Application.Abstractions.Services.User;
using Application.Abstractions.UseCases.User.Contracts;
using Application.DTO.User.Validate;
using Domain.Repositories;
using Domain.User;
using Domain.User.Enums;
using Domain.User.ValueObjects;
using Infrastructure.Exceptions;

namespace Application.Abstractions.UseCases.User;

/// <inheritdoc />
/// <remarks>
/// Раньше на каждого студента шли проверка адреса, вставка, письмо подтверждения и добавление в группу — четыре-пять
/// запросов и bcrypt по очереди. Теперь: проверка строк в памяти, bcrypt параллельно (ограниченно, чтобы не занять
/// все ядра), одна транзакция на всех пользователей и членство в группе, один оператор на все письма подтверждения
/// </remarks>
public sealed class BulkImportStudentsUseCaseManager(
    IUserRepository users,
    IPasswordHashService passwordHash,
    IEmailConfirmationService emailConfirmation,
    IJwtService jwt) : IBulkImportStudentsUseCaseManager
{
    private static readonly int HashParallelism = Math.Clamp(Environment.ProcessorCount / 2, 1, 4);

    /// <inheritdoc />
    public async Task<IReadOnlyList<BulkImportRowResult>> Execute(
        IReadOnlyList<(string PersonalNumber, string FullName)> students,
        Guid? groupId,
        CancellationToken cancellationToken)
    {
        if (students.Count > IBulkImportStudentsUseCaseManager.MaxStudents)
        {
            throw new BusinessException(ErrorCodes.UserImportTooLarge,
                $"В файле больше {IBulkImportStudentsUseCaseManager.MaxStudents} студентов. Разделите список на части");
        }

        var currentUser = jwt.GetCurrentUser();
        UserRolePermissionValidator.ValidateCreate(currentUserRole: currentUser.Role, newUserRole: UserRole.Student);

        var rows = new Row[students.Count];
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var now = DateTimeOffset.UtcNow;
        for (var i = 0; i < students.Count; i++)
        {
            var (personalNumber, fullName) = students[i];
            var address = $"{personalNumber}@urfu.ru";
            try
            {
                var email = new Email(address);
                var name = new FullName(fullName);
                rows[i] = seen.Add(email.Value)
                    ? new Row(fullName, address, TemporaryPasswordGenerator.Generate(), email, name, UUIDNext.Uuid.NewSequential())
                    : Row.Failed(fullName, address, EmailTaken());
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                rows[i] = Row.Failed(fullName, address, exception);
            }
        }

        var valid = rows.Where(x => x.Error is null).ToList();
        var hashes = new string[valid.Count];
        await Parallel.ForAsync(0, valid.Count,
            new ParallelOptions { MaxDegreeOfParallelism = HashParallelism, CancellationToken = cancellationToken },
            (i, _) =>
            {
                hashes[i] = passwordHash.Hash(valid[i].Password!);
                return ValueTask.CompletedTask;
            });

        var models = valid.Select((row, i) => new UserModel(
            id: row.Id,
            email: row.EmailValue!,
            fullName: row.FullNameValue!,
            password: new PasswordHash(hashes[i]),
            role: UserRole.Student,
            isActive: true,
            mustChangePassword: true,
            createdBy: currentUser.UserId,
            createdAt: now,
            updatedAt: now,
            avatarPath: null,
            avatarUpdatedAt: null,
            phone: null,
            telegram: null,
            vk: null)).ToList();

        var created = await users.CreateUsersAsync(models, groupId, cancellationToken)
                      ?? throw new BusinessException(ErrorCodes.GroupNotFound, "Группа не найдена");
        var createdIds = created.ToHashSet();
        if (createdIds.Count > 0)
        {
            await emailConfirmation.TrySendManyAsync(created, cancellationToken);
        }

        return rows
            .Select(x => x.Error is null && !createdIds.Contains(x.Id) ? x with { Error = EmailTaken() } : x)
            .Select(x => new BulkImportRowResult(x.FullName, x.Email, x.Error is null ? x.Password : null, x.Error))
            .ToList();
    }

    private static BusinessException EmailTaken() =>
        new(ErrorCodes.UserEmailTaken, "Пользователь с такой почтой уже существует");

    private sealed record Row(string FullName, string Email, string? Password, Email? EmailValue, FullName? FullNameValue,
        Guid Id, Exception? Error = null)
    {
        public static Row Failed(string fullName, string email, Exception error) =>
            new(fullName, email, null, null, null, Guid.Empty, error);
    }
}
