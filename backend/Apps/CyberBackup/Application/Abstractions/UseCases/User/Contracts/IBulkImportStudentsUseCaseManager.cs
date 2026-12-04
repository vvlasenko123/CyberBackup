namespace Application.Abstractions.UseCases.User.Contracts;

/// <summary>
/// Строка результата массового импорта: временный пароль есть только у созданной учётной записи,
/// ошибка — только у несозданной (исключение отображается в тело ошибки API как раньше)
/// </summary>
public sealed record BulkImportRowResult(string FullName, string Email, string? Password, Exception? Error)
{
    public bool Success => Error is null;
}

/// <summary>
/// Массовый импорт студентов (RTF-список): пачкой, в одной транзакции
/// </summary>
public interface IBulkImportStudentsUseCaseManager
{
    /// <summary>Наибольшее число студентов в одном файле</summary>
    const int MaxStudents = 2000;

    /// <summary>
    /// Создать студентов и при необходимости добавить их в группу. Строки результата — в порядке файла
    /// </summary>
    Task<IReadOnlyList<BulkImportRowResult>> Execute(
        IReadOnlyList<(string PersonalNumber, string FullName)> students,
        Guid? groupId,
        CancellationToken cancellationToken);
}
