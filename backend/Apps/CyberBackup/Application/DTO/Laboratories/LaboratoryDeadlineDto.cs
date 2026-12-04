namespace Application.DTO.Laboratories;

/// <summary>
/// Срок сдачи работы для календаря (С11, макет m14): видны только сроки работ, доступных пользователю
/// </summary>
public sealed record LaboratoryDeadlineDto
{
    public Guid LaboratoryId { get; init; }
    public string Title { get; init; } = string.Empty;
    public string Block { get; init; } = string.Empty;
    public DateTimeOffset DeadlineAtUtc { get; init; }
}
