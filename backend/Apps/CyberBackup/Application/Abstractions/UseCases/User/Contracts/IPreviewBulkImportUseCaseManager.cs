namespace Application.Abstractions.UseCases.User.Contracts;

/// <summary>
/// Итог проверки строки файла импорта до создания учётных записей (макет m08)
/// </summary>
public enum BulkImportPreviewStatus
{
    /// <summary>Будет создана</summary>
    Ready = 0,
    /// <summary>ФИО или почта не проходят проверку</summary>
    Invalid = 1,
    /// <summary>Та же почта уже встречалась выше в этом файле</summary>
    Duplicate = 2,
    /// <summary>Почта занята существующей учётной записью</summary>
    Taken = 3
}

/// <summary>
/// Строка предпросмотра: номер строки файла (с 1), распознанные данные и итог; у занятой почты — кем она занята
/// </summary>
public sealed record BulkImportPreviewRow(
    int Row,
    string PersonalNumber,
    string FullName,
    string Email,
    BulkImportPreviewStatus Status,
    string? Message,
    string? TakenBy);

/// <summary>
/// Предпросмотр файла импорта: строки и сколько будет создано и пропущено
/// </summary>
public sealed record BulkImportPreview(IReadOnlyList<BulkImportPreviewRow> Rows, int Ready, int Skipped);

/// <summary>
/// Проверка файла импорта без записи в базу: те же правила, что у <see cref="IBulkImportStudentsUseCaseManager"/>
/// </summary>
public interface IPreviewBulkImportUseCaseManager
{
    /// <summary>
    /// Проверить строки: формат ФИО и почты, повторы в файле, занятые адреса (одним запросом)
    /// </summary>
    Task<BulkImportPreview> Execute(IReadOnlyList<(string PersonalNumber, string FullName)> students,
        CancellationToken cancellationToken);
}
