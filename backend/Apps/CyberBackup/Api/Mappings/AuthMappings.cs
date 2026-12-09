using Api.Controllers.Models.Request;
using Application.DTO.Auth;

namespace Api.Mappings;

/// <summary>
/// Явное отображение запросов входа и регистрации в DTO прикладного слоя
/// </summary>
public static class AuthMappings
{
    /// <summary>Запрос регистрации → DTO регистрации</summary>
    public static RegisterRequestDto ToDto(this RegisterRequest request) =>
        new(request.Email, request.FullName, request.Password);

    /// <summary>Запрос входа → DTO входа</summary>
    public static LoginRequestDto ToDto(this LoginRequest request) =>
        new(request.Email, request.Password);
}
