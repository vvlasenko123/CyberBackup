using Domain.Laboratories.Enums;

namespace Application.DTO.Laboratories;

/// <summary>
/// Что проверяем: чей флаг, по какой работе и какое значение прислано
/// </summary>
/// <param name="StudentId">Студент, сдающий флаг</param>
/// <param name="LaboratoryId">Лабораторная работа</param>
/// <param name="SubmittedFlag">Присланное значение как есть</param>
public sealed record FlagVerificationRequest(Guid StudentId, Guid LaboratoryId, string SubmittedFlag)
{
    /// <summary>
    /// Режим флага работы; по умолчанию общий флаг
    /// </summary>
    public LaboratoryFlagMode Mode { get; init; } = LaboratoryFlagMode.Static;
}

/// <summary>
/// Итог проверки флага
/// </summary>
/// <param name="IsCorrect">Флаг совпал с ожидаемым значением</param>
/// <param name="ForeignFlagOwnerId">Неверный флаг оказался персональным флагом другого студента этой работы (CB-18)</param>
public sealed record FlagVerificationResult(bool IsCorrect, Guid? ForeignFlagOwnerId = null);
