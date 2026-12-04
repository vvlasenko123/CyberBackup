using Application.Abstractions.Services.Auth.Contracts;
using Application.Abstractions.UseCases.User.Contracts;
using Application.DTO.User.Validate;
using Domain.Repositories;
using Domain.User.Enums;
using Domain.User.ValueObjects;
using Infrastructure.Exceptions;

namespace Application.Abstractions.UseCases.User;

/// <inheritdoc />
/// <remarks>
/// Ничего не пишет: пароли не создаются и не хэшируются, письма не уходят. Адрес строится так же, как при импорте
/// (<c>личный номер@urfu.ru</c>), поэтому предпросмотр совпадает с тем, что потом создаст импорт
/// </remarks>
public sealed class PreviewBulkImportUseCaseManager(IUserRepository users, IJwtService jwt) : IPreviewBulkImportUseCaseManager
{
    /// <inheritdoc />
    public async Task<BulkImportPreview> Execute(IReadOnlyList<(string PersonalNumber, string FullName)> students,
        CancellationToken cancellationToken)
    {
        if (students.Count > IBulkImportStudentsUseCaseManager.MaxStudents)
        {
            throw new BusinessException(ErrorCodes.UserImportTooLarge,
                $"В файле больше {IBulkImportStudentsUseCaseManager.MaxStudents} студентов. Разделите список на части");
        }

        var currentUser = jwt.GetCurrentUser();
        UserRolePermissionValidator.ValidateCreate(currentUserRole: currentUser.Role, newUserRole: UserRole.Student);

        var parsed = new List<(int Row, string Number, string Name, string Address, string? Email, string? Error)>(students.Count);
        for (var i = 0; i < students.Count; i++)
        {
            var (number, name) = students[i];
            var address = $"{number}@urfu.ru";
            try
            {
                var email = new Email(address);
                _ = new FullName(name);
                parsed.Add((i + 1, number, name, address, email.Value, null));
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                parsed.Add((i + 1, number, name, address, null, exception.Message));
            }
        }

        var taken = await users.GetFullNamesByEmailsAsync(
            parsed.Where(x => x.Email is not null).Select(x => x.Email!).ToList(), cancellationToken);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var rows = new List<BulkImportPreviewRow>(parsed.Count);
        foreach (var row in parsed)
        {
            if (row.Email is null)
            {
                rows.Add(new(row.Row, row.Number, row.Name, row.Address, BulkImportPreviewStatus.Invalid, row.Error, null));
            }
            else if (!seen.Add(row.Email))
            {
                rows.Add(new(row.Row, row.Number, row.Name, row.Address, BulkImportPreviewStatus.Duplicate,
                    "Эта почта уже есть выше в файле", null));
            }
            else if (taken.TryGetValue(row.Email.ToLowerInvariant(), out var owner))
            {
                rows.Add(new(row.Row, row.Number, row.Name, row.Address, BulkImportPreviewStatus.Taken,
                    "Пользователь с такой почтой уже существует", owner));
            }
            else
            {
                rows.Add(new(row.Row, row.Number, row.Name, row.Address, BulkImportPreviewStatus.Ready, null, null));
            }
        }

        var ready = rows.Count(x => x.Status == BulkImportPreviewStatus.Ready);
        return new BulkImportPreview(rows, ready, rows.Count - ready);
    }
}
