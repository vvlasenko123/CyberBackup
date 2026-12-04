using Domain.User;
using Domain.User.ValueObjects;

namespace Domain.Repositories;

/// <summary>
/// Пользовательский репозиторий
/// </summary>
public interface IUserRepository
{
    /// <summary>
    /// Создать пользователя
    /// </summary>
    Task CreateUserAsync(UserModel userModel, CancellationToken cancellationToken);

    /// <summary>
    /// Изменить пользователя. Смена адреса снимает его подтверждение и гасит ссылки из писем на прежний адрес
    /// </summary>
    Task UpdateUserAsync(UserModel userModel, CancellationToken cancellationToken);

    /// <summary>
    /// Отметить адрес подтверждённым без письма (доверенный источник, например сид суперадминистратора)
    /// </summary>
    Task MarkEmailConfirmedAsync(Guid userId, DateTimeOffset confirmedAtUtc, CancellationToken cancellationToken);

    /// <summary>
    /// Удалить пользователя
    /// </summary>
    Task<string?> DeleteUserAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>
    /// Получить состояние аватара пользователя, null - пользователя нет
    /// </summary>
    Task<UserAvatarState?> GetAvatarStateAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>
    /// Задать аватар и вернуть вытесненный ключ. Строка пользователя блокируется на время транзакции.
    /// Если исход коммита неизвестен, выбрасывается <see cref="AvatarWriteOutcomeUnknownException"/>
    /// </summary>
    Task<AvatarChangeResult> SetAvatarAsync(
        Guid userId,
        string avatarPath,
        DateTimeOffset avatarUpdatedAt,
        CancellationToken cancellationToken);

    /// <summary>
    /// Очистить аватар и вернуть прежний ключ. Строка пользователя блокируется на время транзакции
    /// </summary>
    Task<AvatarChangeResult> ClearAvatarAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>
    /// Заменить контакты и текст «О себе» пользователя, false - пользователя нет
    /// </summary>
    Task<bool> UpdateContactsAsync(
        Guid userId,
        PhoneNumber? phone,
        string? telegram,
        string? vk,
        string? about,
        DateTimeOffset updatedAt,
        CancellationToken cancellationToken);

    /// <summary>
    /// Получить пользователя по id
    /// </summary>
    Task<UserModel?> GetByIdAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>
    /// Получить всех пользователей
    /// </summary>
    Task<IReadOnlyCollection<UserModel>> GetAllAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Страница пользователей в порядке списка администратора (роль по убыванию, новые выше) и общее число.
    /// <paramref name="likePattern"/> — шаблон LIKE в нижнем регистре по ФИО или почте, <c>null</c> — без поиска
    /// </summary>
    Task<(IReadOnlyCollection<UserModel> Items, int TotalCount)> GetPageAsync(int offset, int limit, string? likePattern,
        CancellationToken cancellationToken);

    /// <summary>
    /// Проверить, занят ли email при регистрации пользователя
    /// </summary>
    Task<bool> ExistsByEmailAsync(string email, CancellationToken cancellationToken);

    /// <summary>
    /// Проверить, занят ли email другим пользователем
    /// </summary>
    Task<bool> ExistsByEmailForAnotherUserAsync(Guid userId, string email, CancellationToken cancellationToken);

    /// <summary>
    /// Получить пользователя по email
    /// </summary>
    Task<UserModel?> GetByEmailAsync(string email, CancellationToken cancellationToken);
    
    /// <summary>
    /// Сменить пароль пользователя
    /// </summary>
    Task ChangePasswordAsync(Guid userId, PasswordHash passwordHash, CancellationToken cancellationToken);

    /// <summary>
    /// Получить ID студентов преподавателя (через группы)
    /// </summary>
    Task<IReadOnlyCollection<Guid>> GetStudentIdsByTeacherAsync(Guid teacherId, CancellationToken cancellationToken);

    /// <summary>
    /// Получить ID всех пользователей с заданными ролями
    /// </summary>
    Task<IReadOnlyCollection<Guid>> GetUserIdsByRolesAsync(IEnumerable<int> roles, CancellationToken cancellationToken);

    /// <summary>
    /// Создать пользователей пачкой в одной транзакции и, если задана <paramref name="groupId"/>, добавить их в группу.
    /// Пользователь, чей адрес уже занят (без учёта регистра), пропускается
    /// </summary>
    /// <returns><c>null</c>, если группы нет (ничего не создано), иначе идентификаторы созданных</returns>
    Task<IReadOnlyCollection<Guid>?> CreateUsersAsync(IReadOnlyCollection<UserModel> users, Guid? groupId,
        CancellationToken cancellationToken);

    /// <summary>
    /// Страница пользователей по фильтру роли, группы и поиска, с группами каждого и счётчиками по ролям
    /// </summary>
    Task<UserListPage> GetListPageAsync(UserListFilter filter, CancellationToken cancellationToken);

    /// <summary>
    /// ФИО пользователей с этими адресами (сравнение без учёта регистра); ключ — адрес в нижнем регистре
    /// </summary>
    Task<IReadOnlyDictionary<string, string>> GetFullNamesByEmailsAsync(IReadOnlyCollection<string> emails,
        CancellationToken cancellationToken);
}
