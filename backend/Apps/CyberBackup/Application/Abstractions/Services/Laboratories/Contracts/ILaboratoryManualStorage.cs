namespace Application.Abstractions.Services.Laboratories.Contracts;

/// <summary>
/// Файлы методичек в объектном хранилище (префикс <c>laboratory-manuals/</c>)
/// </summary>
public interface ILaboratoryManualStorage
{
    /// <summary>
    /// Записать файл под новым именем объекта и вернуть путь
    /// </summary>
    Task<string> SaveAsync(Stream content, long length, string extension, string contentType, CancellationToken cancellationToken);

    /// <summary>
    /// Передать диапазон файла в целевой поток
    /// </summary>
    Task CopyToAsync(string storagePath, Stream destination, long offset, long length, CancellationToken cancellationToken);

    /// <summary>
    /// Удалить объект; сбой пишется в журнал и не пробрасывается
    /// </summary>
    Task DeleteAsync(string storagePath, CancellationToken cancellationToken);
}
