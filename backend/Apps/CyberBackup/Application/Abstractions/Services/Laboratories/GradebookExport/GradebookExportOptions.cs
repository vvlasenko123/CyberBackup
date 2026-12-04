using Microsoft.Extensions.Options;

namespace Application.Abstractions.Services.Laboratories.GradebookExport;

/// <summary>
/// Ограничения выгрузки ведомости в xlsx (секция <c>GradebookExportOptions</c>)
/// </summary>
public sealed class GradebookExportOptions : IValidateOptions<GradebookExportOptions>
{
    /// <summary>Сколько выгрузок одновременно строит один экземпляр API; остальные получают 429</summary>
    public int MaxConcurrentExports { get; init; } = 2;

    /// <summary>Наибольшее число строк в одной выгрузке</summary>
    public int MaxRows { get; init; } = 20_000;

    /// <summary>Через сколько секунд советовать повтор, если все слоты заняты</summary>
    public int RetryAfterSeconds { get; init; } = 10;

    /// <inheritdoc />
    public ValidateOptionsResult Validate(string? name, GradebookExportOptions options)
    {
        if (options.MaxConcurrentExports is < 1 or > 64)
            return ValidateOptionsResult.Fail("GradebookExportOptions: MaxConcurrentExports 1–64.");
        if (options.MaxRows is < 1 or > 1_000_000)
            return ValidateOptionsResult.Fail("GradebookExportOptions: MaxRows 1–1000000.");
        if (options.RetryAfterSeconds is < 1 or > 3600)
            return ValidateOptionsResult.Fail("GradebookExportOptions: RetryAfterSeconds 1–3600.");
        return ValidateOptionsResult.Success;
    }
}
