using Application.DTO.Auth;

namespace Application.Abstractions.UseCases.Auth.Contracts;

/// <summary>Продление и завершение сессии.</summary>
public interface IRefreshSessionUseCaseManager
{
    Task<LoginResultDto?> Execute(string refreshToken, CancellationToken cancellationToken);
    Task Logout(string refreshToken, CancellationToken cancellationToken);
}
