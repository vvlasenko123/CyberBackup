using Api.Errors;
using Infrastructure.Exceptions;
using Api.Controllers.Models.Request;
using Api.Controllers.Models.Response;
using Application.Abstractions.UseCases.User.Contracts;
using Application.DTO;
using Application.DTO.User;
using AutoMapper;
using Domain.User.Enums;
using Infrastructure.Core.Controllers.Public;
using Infrastructure.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Security.Auth.Admin.Constants;

namespace Api.Controllers;

/// <summary>
/// Контроллер с пользователями.
/// </summary>
[ApiController]
[Route("api/v1/user")]
public class UserController : PublicController
{
    private readonly IMapper _mapper;
    private readonly ICreateUserUseCaseManager _createUserUseCaseManager;
    private readonly IUpdateUserUseCaseManager _updateUserUseCaseManager;
    private readonly IDeleteUserUseCaseManager _deleteUserUseCaseManager;
    private readonly IGetUserUseCaseManager _getUserUseCaseManager;

    public UserController(
        IMapper mapper,
        ICreateUserUseCaseManager createUserUseCaseManager,
        IUpdateUserUseCaseManager updateUserUseCaseManager,
        IDeleteUserUseCaseManager deleteUserUseCaseManager,
        IGetUserUseCaseManager getUserUseCaseManager)
    {
        _mapper = mapper;
        _createUserUseCaseManager = createUserUseCaseManager;
        _updateUserUseCaseManager = updateUserUseCaseManager;
        _deleteUserUseCaseManager = deleteUserUseCaseManager;
        _getUserUseCaseManager = getUserUseCaseManager;
    }

    /// <summary>
    /// Создать пользователя
    /// </summary>
    [Authorize(Roles = AuthRoleNames.AdminOrSuperAdmin)]
    [HttpPost("create")]
    public async Task<IActionResult> CreateUser(
        CreateUserRequest request,
        CancellationToken token)
    {
        var dto = _mapper.Map<UserDto>(request);

        await _createUserUseCaseManager.Execute(dto, token);
        return Created();
    }

    /// <summary>
    /// Изменить пользователя
    /// </summary>
    [Authorize(Roles = AuthRoleNames.AdminOrSuperAdmin)]
    [HttpPut("update/{id:guid}")]
    public async Task<IActionResult> UpdateUser(Guid id, UpdateUserRequest request, CancellationToken token)
    {
        var dto = _mapper.Map<UpdateUserDto>(request) with
        {
            Id = id
        };

        await _updateUserUseCaseManager.Execute(dto, token);

        return NoContent();
    }

    /// <summary>
    /// Удалить пользователя
    /// </summary>
    [Authorize(Roles = AuthRoleNames.AdminOrSuperAdmin)]
    [HttpDelete("delete/{id:guid}")]
    public async Task<IActionResult> DeleteUser(Guid id, CancellationToken token)
    {
        await _deleteUserUseCaseManager.Execute(id, token);

        return NoContent();
    }

    /// <summary>
    /// Получить пользователя
    /// </summary>
    [Authorize]
    [HttpGet("get/{id:guid}")]
    public async Task<IActionResult> GetUser(Guid id, CancellationToken token)
    {
        var user = await _getUserUseCaseManager.Execute(id, token);

        if (user is null)
        {
            throw new BusinessException(ErrorCodes.UserNotFound, "Пользователь не найден");
        }

        var response = _mapper.Map<UserResponse>(user);

        return Ok(response);
    }

    /// <summary>
    /// Получить пользователей. Без <c>page</c>/<c>pageSize</c> — прежний массив целиком; с ними — страница
    /// <c>{ items, totalCount, page, pageSize }</c> (не больше 100 строк) с поиском <c>search</c> по ФИО и почте
    /// </summary>
    [Authorize(Roles = AuthRoleNames.AdminOrSuperAdmin)]
    [HttpGet("get-all")]
    public async Task<IActionResult> GetAllUsers(
        [FromQuery] int? page,
        [FromQuery] int? pageSize,
        [FromQuery] string? search,
        [FromQuery] string? role,
        [FromQuery] Guid? groupId,
        CancellationToken token)
    {
        if (PageQuery.From(page, pageSize) is { } pageQuery)
        {
            // Макет m07: вкладки ролей со счётчиками, фильтр группы и группы в строке
            var result = await _getUserUseCaseManager.Execute(pageQuery, search, RolesOf(role), groupId, token);
            var items = result.Items.Select(user => new UserListItemResponse(
                    _mapper.Map<UserResponse>(user),
                    result.GroupNames.TryGetValue(user.Id, out var names) ? names : []))
                .ToList();
            return Ok(new UserListResponse(items, result.TotalCount, pageQuery.Page, pageQuery.PageSize,
                new UserRoleCountsResponse(
                    result.RoleCounts.GetValueOrDefault(UserRole.Student),
                    result.RoleCounts.GetValueOrDefault(UserRole.Teacher),
                    result.RoleCounts.GetValueOrDefault(UserRole.Admin) + result.RoleCounts.GetValueOrDefault(UserRole.SuperAdmin))));
        }

        var users = await _getUserUseCaseManager.Execute(token);
        var response = _mapper.Map<IReadOnlyCollection<UserResponse>>(users);

        return Ok(response);
    }

    private static IReadOnlyCollection<UserRole>? RolesOf(string? role) => role?.Trim().ToLowerInvariant() switch
    {
        null or "" => null,
        "student" => [UserRole.Student],
        "teacher" => [UserRole.Teacher],
        "admin" => [UserRole.Admin, UserRole.SuperAdmin],
        _ => throw new BusinessException(ErrorCodes.RequestInvalid, "Роль: student, teacher или admin")
    };

    /// <summary>
    /// Предпросмотр импорта студентов (макет m08): разбирает RTF и проверяет строки, ничего не создавая —
    /// ни учётных записей, ни паролей, ни писем
    /// </summary>
    [Authorize(Roles = AuthRoleNames.AdminOrSuperAdmin)]
    [HttpPost("bulk-import/preview")]
    [Consumes("multipart/form-data")]
    public async Task<IActionResult> PreviewBulkImport(
        IFormFile file,
        [FromServices] IPreviewBulkImportUseCaseManager preview,
        CancellationToken token)
    {
        if (file is null || file.Length == 0)
            throw new BusinessException(ErrorCodes.UserImportFileRequired, "Файл не выбран");

        var students = RtfStudentParser.Parse(file.OpenReadStream());
        if (students.Count == 0)
            throw new BusinessException(ErrorCodes.UserImportNoStudents, "Не удалось распознать студентов в файле");

        var result = await preview.Execute(students, token);
        return Ok(new
        {
            Rows = result.Rows.Select(row => new
            {
                row.Row, row.PersonalNumber, row.FullName, row.Email,
                Status = row.Status.ToString().ToLowerInvariant(),
                row.Message, row.TakenBy
            }),
            result.Ready,
            result.Skipped
        });
    }

    /// <summary>
    /// Массовый импорт студентов из RTF-файла
    /// </summary>
    [Authorize(Roles = AuthRoleNames.AdminOrSuperAdmin)]
    [HttpPost("bulk-import")]
    [Consumes("multipart/form-data")]
    public async Task<IActionResult> BulkImportStudents(
        IFormFile file,
        [FromForm] Guid? groupId,
        [FromServices] IBulkImportStudentsUseCaseManager bulkImport,
        [FromServices] ILogger<UserController> logger,
        CancellationToken token)
    {
        if (file is null || file.Length == 0)
            throw new BusinessException(ErrorCodes.UserImportFileRequired, "Файл не выбран");

        var students = RtfStudentParser.Parse(file.OpenReadStream());

        if (students.Count == 0)
            throw new BusinessException(ErrorCodes.UserImportNoStudents, "Не удалось распознать студентов в файле");

        var rows = await bulkImport.Execute(students, groupId, token);
        var results = new List<object>(rows.Count);
        foreach (var row in rows)
        {
            if (row.Error is null)
            {
                // Случайный временный пароль показывается администратору один раз (в этом ответе);
                // при первом входе пользователь обязан его сменить (mustChangePassword = true)
                results.Add(new { row.FullName, row.Email, row.Password, Success = true });
                continue;
            }

            var (status, error) = ApiErrors.FromException(row.Error);
            if (status >= StatusCodes.Status500InternalServerError)
                logger.LogError(row.Error, "Не удалось импортировать студента");

            results.Add(new { row.FullName, row.Email, Success = false, Error = error });
        }

        return Ok(new { Imported = results });
    }
}