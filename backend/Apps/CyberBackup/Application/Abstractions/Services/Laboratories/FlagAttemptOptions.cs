using Microsoft.Extensions.Options;

namespace Application.Abstractions.Services.Laboratories;

/// <summary>
/// Лимит неверных попыток сдачи флага на пару «студент — работа».
/// Секция конфигурации <c>FlagAttemptOptions</c>, например <c>FlagAttemptOptions__MaxFailedAttempts=10</c>
/// </summary>
public sealed class FlagAttemptOptions : IValidateOptions<FlagAttemptOptions>
{
    /// <summary>
    /// Сколько неверных попыток разрешено в скользящем окне
    /// </summary>
    public int MaxFailedAttempts { get; init; } = 10;

    /// <summary>
    /// Длина скользящего окна: попытка старше окна перестаёт учитываться
    /// </summary>
    public TimeSpan Window { get; init; } = TimeSpan.FromMinutes(15);

    /// <inheritdoc />
    public ValidateOptionsResult Validate(string? name, FlagAttemptOptions options)
    {
        if (options.MaxFailedAttempts is < 1 or > 1000)
        {
            return ValidateOptionsResult.Fail("Лимит попыток сдачи флага должен быть от 1 до 1000.");
        }

        if (options.Window < TimeSpan.FromSeconds(1) || options.Window > TimeSpan.FromDays(1))
        {
            return ValidateOptionsResult.Fail("Окно попыток сдачи флага должно быть от 1 секунды до 1 суток.");
        }

        return ValidateOptionsResult.Success;
    }
}
