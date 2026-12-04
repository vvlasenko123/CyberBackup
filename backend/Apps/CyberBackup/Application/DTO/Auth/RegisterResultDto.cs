namespace Application.DTO.Auth;

/// <summary>
/// Результат регистрации.
/// </summary>
/// <remarks>
/// Наружу не отдаётся: клиент получает одинаковый ответ и для нового, и для занятого адреса,
/// чтобы по регистрации нельзя было перебирать существующие почты.
/// </remarks>
/// <param name="Created">Создан ли новый пользователь.</param>
public sealed record RegisterResultDto(bool Created);
