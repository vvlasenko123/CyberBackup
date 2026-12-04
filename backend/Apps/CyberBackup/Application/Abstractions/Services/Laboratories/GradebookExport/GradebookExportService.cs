using Application.Abstractions.Services.Auth;
using Application.Abstractions.Services.Auth.Contracts;
using Application.Abstractions.Services.Laboratories.Contracts;
using Domain.User.Enums;
using Infrastructure.Exceptions;
using Microsoft.Extensions.Options;

namespace Application.Abstractions.Services.Laboratories.GradebookExport;

/// <summary>
/// Выгрузка ведомости в xlsx
/// </summary>
public interface IGradebookExportService
{
    /// <summary>
    /// Записать ведомость текущего преподавателя (администратора — всю) в <paramref name="destination"/>.
    /// Если все слоты выгрузки заняты — <see cref="RequestRateLimitedException"/> (429), если строк больше лимита —
    /// <see cref="LaboratoryException"/> с кодом <c>gradebook.export_too_large</c>; в обоих случаях поток не тронут
    /// </summary>
    Task ExportAsync(Stream destination, CancellationToken cancellationToken);
}

/// <inheritdoc />
public sealed class GradebookExportService(
    ILaboratoryRepository repository,
    IJwtService jwt,
    GradebookExportGate gate,
    IOptions<GradebookExportOptions> options) : IGradebookExportService
{
    /// <inheritdoc />
    public async Task ExportAsync(Stream destination, CancellationToken cancellationToken)
    {
        var settings = options.Value;
        using var slot = gate.TryEnter() ?? throw new RequestRateLimitedException(settings.RetryAfterSeconds);

        var user = jwt.GetCurrentUser();
        // Берём на строку больше лимита: так превышение видно без отдельного COUNT
        var rows = await repository.GetTeacherGradebookForExportAsync(user.UserId,
            user.Role is UserRole.Admin or UserRole.SuperAdmin, settings.MaxRows + 1, cancellationToken);
        if (rows.Count > settings.MaxRows)
        {
            throw new LaboratoryException(ErrorCodes.GradebookExportTooLarge,
                $"В ведомости больше {settings.MaxRows} строк. Обратитесь к администратору, чтобы выгрузить её частями");
        }

        cancellationToken.ThrowIfCancellationRequested();
        GradebookWorkbookWriter.Write(rows, destination);
    }
}
