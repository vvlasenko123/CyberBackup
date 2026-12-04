namespace Domain.Laboratories.Enums;

/// <summary>
/// Как проверяется флаг лабораторной работы
/// </summary>
public enum LaboratoryFlagMode
{
    /// <summary>
    /// Общий флаг: одно ожидаемое значение на всю работу (хэш в <c>expected_flag_hash</c>)
    /// </summary>
    Static = 0,

    /// <summary>
    /// Персональный флаг: у каждого студента своё значение, вычисляемое из секрета работы и ключа стенда
    /// </summary>
    Personal = 1
}
