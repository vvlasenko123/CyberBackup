using Domain.Laboratories.Enums;

namespace Application.DTO.Laboratories;

/// <summary>
/// Страничный результат
/// </summary>
public sealed record PagedResultDto<T>(
    IReadOnlyCollection<T> Items,
    int TotalCount,
    int Page,
    int PageSize);

