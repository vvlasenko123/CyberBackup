using Application.Abstractions.Services.Laboratories.Contracts;
using Application.DTO.Laboratories;
using Domain.Laboratories.Enums;

namespace Application.Abstractions.Services.Laboratories;

/// <summary>
/// Персональный флаг (CB-18): ожидаемое значение вычисляется для текущего студента из секрета работы и ключа стенда,
/// сравнение за постоянное время. Неверное значение, совпавшее по форме с шаблоном, сверяется с флагами остальных
/// студентов работы одним запросом списка и вычислением в памяти — так находится владелец раздачи
/// </summary>
public sealed class PersonalLaboratoryFlagVerifier : ILaboratoryFlagVerifier
{
    private readonly ILaboratoryRepository _repository;
    private readonly IPersonalFlagService _personalFlags;

    public PersonalLaboratoryFlagVerifier(ILaboratoryRepository repository, IPersonalFlagService personalFlags)
    {
        _repository = repository;
        _personalFlags = personalFlags;
    }

    /// <inheritdoc />
    public async Task<FlagVerificationResult> VerifyAsync(
        FlagVerificationRequest request,
        CancellationToken cancellationToken)
    {
        var settings = await _repository.GetFlagSettingsAsync(request.LaboratoryId, cancellationToken);

        if (settings is not { Mode: LaboratoryFlagMode.Personal, SecretProtected: not null, Template: not null })
        {
            return new FlagVerificationResult(false);
        }

        // Без ключей сервера проверить нельзя: исключение, попытка не тратится
        var secret = _personalFlags.UnprotectSecret(request.LaboratoryId, settings.SecretProtected);
        var submitted = request.SubmittedFlag.Trim();
        var expected = PersonalFlagFormula.ExpectedFlag(
            settings.Template,
            secret,
            _personalFlags.StandKey(request.LaboratoryId, request.StudentId));

        if (PersonalFlagFormula.FixedTimeEquals(expected, submitted))
        {
            return new FlagVerificationResult(true);
        }

        // Значение другой формы не может быть чьим-то персональным флагом — список студентов не читаем
        if (!PersonalFlagFormula.TryExtractDigest(settings.Template, submitted, out var digest))
        {
            return new FlagVerificationResult(false);
        }

        var candidates = await _repository.GetFlagCandidateStudentIdsAsync(
            request.LaboratoryId,
            request.StudentId,
            cancellationToken);

        foreach (var candidate in candidates)
        {
            var candidateDigest = PersonalFlagFormula.Digest(
                secret,
                _personalFlags.StandKey(request.LaboratoryId, candidate));

            if (string.Equals(candidateDigest, digest, StringComparison.Ordinal))
            {
                return new FlagVerificationResult(false, candidate);
            }
        }

        return new FlagVerificationResult(false);
    }
}
