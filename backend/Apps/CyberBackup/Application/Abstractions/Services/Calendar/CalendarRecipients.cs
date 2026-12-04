using Domain.Repositories;
using Domain.User.Enums;

namespace Application.Abstractions.Services.Calendar;

/// <summary>
/// Кто видит событие календаря, а значит получает о нём уведомления: событие администратора — все студенты
/// и преподаватели, событие преподавателя — студенты его групп. Автор в список не входит.
/// </summary>
internal static class CalendarRecipients
{
    public static async Task<IReadOnlyCollection<Guid>> GetAsync(
        IUserRepository users,
        Guid authorId,
        UserRole authorRole,
        bool includeAdminsForTeacherEvent,
        CancellationToken cancellationToken)
    {
        IEnumerable<Guid> recipients;
        if (authorRole is UserRole.Admin or UserRole.SuperAdmin)
        {
            recipients = await users.GetUserIdsByRolesAsync([(int)UserRole.Student, (int)UserRole.Teacher], cancellationToken);
        }
        else if (authorRole == UserRole.Teacher)
        {
            recipients = await users.GetStudentIdsByTeacherAsync(authorId, cancellationToken);
            if (includeAdminsForTeacherEvent)
            {
                recipients = recipients.Concat(await users.GetUserIdsByRolesAsync(
                    [(int)UserRole.Admin, (int)UserRole.SuperAdmin], cancellationToken));
            }
        }
        else
        {
            return [];
        }

        return recipients.Where(id => id != authorId).Distinct().ToList();
    }
}
