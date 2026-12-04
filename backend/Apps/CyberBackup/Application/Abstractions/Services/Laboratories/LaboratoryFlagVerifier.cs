using Application.Abstractions.Services.Laboratories.Contracts;
using Application.DTO.Laboratories;

namespace Application.Abstractions.Services.Laboratories;

/// <summary>
/// Общий флаг работы: ожидаемое значение — один хэш на работу (<c>laboratory_works.expected_flag_hash</c>),
/// сравнение хэшей за постоянное время
/// </summary>
public sealed class LaboratoryFlagVerifier : ILaboratoryFlagVerifier
{
    private readonly ILaboratoryRepository _repository;
    private readonly ILaboratoryFlagHashService _flagHashService;

    public LaboratoryFlagVerifier(ILaboratoryRepository repository, ILaboratoryFlagHashService flagHashService)
    {
        _repository = repository;
        _flagHashService = flagHashService;
    }

    /// <inheritdoc />
    public async Task<FlagVerificationResult> VerifyAsync(
        FlagVerificationRequest request,
        CancellationToken cancellationToken)
    {
        var expectedHash = await _repository.GetExpectedFlagHashAsync(request.LaboratoryId, cancellationToken);
        var isCorrect = !string.IsNullOrWhiteSpace(expectedHash)
                        && _flagHashService.VerifyFlag(request.SubmittedFlag, expectedHash);

        return new FlagVerificationResult(isCorrect);
    }
}
