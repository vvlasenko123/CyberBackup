using Api.Controllers.Models.Request;
using Api.Controllers.Models.Response;
using Application.Abstractions.Services.Auth.Contracts;
using Application.Abstractions.Services.Calendar.Contracts;
using Application.Abstractions.UseCases.Calendar.Contracts;
using Application.DTO.Calendar;
using AutoMapper;
using Domain.Calendar;
using Infrastructure.Exceptions;
using Infrastructure.Core.Controllers.Public;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Security.Auth.Admin.Constants;

namespace Api.Controllers;

/// <summary>
/// Контроллер календаря
/// </summary>
[ApiController]
[Route("calendar")]
[Authorize]
public sealed class CalendarController : PublicController
{
    private readonly IMapper _mapper;
    private readonly ICreateCalendarEventUseCaseManager _createCalendarEventUseCaseManager;
    private readonly IGetCalendarEventsUseCaseManager _getCalendarEventsUseCaseManager;
    private readonly ICalendarEventService _calendarEventService;
    private readonly IJwtService _jwtService;

    public CalendarController(
        IMapper mapper,
        ICreateCalendarEventUseCaseManager createCalendarEventUseCaseManager,
        IGetCalendarEventsUseCaseManager getCalendarEventsUseCaseManager,
        ICalendarEventService calendarEventService,
        IJwtService jwtService)
    {
        _mapper = mapper;
        _createCalendarEventUseCaseManager = createCalendarEventUseCaseManager;
        _getCalendarEventsUseCaseManager = getCalendarEventsUseCaseManager;
        _calendarEventService = calendarEventService;
        _jwtService = jwtService;
    }

    /// <summary>
    /// Создать событие календаря
    /// </summary>
    [HttpPost("event")]
    [Authorize(Roles = AuthRoleNames.Teacher + "," + AuthRoleNames.AdminOrSuperAdmin)]
    public async Task<IActionResult> CreateEvent(CreateCalendarEventRequest request, CancellationToken token)
    {
        var dto = _mapper.Map<CalendarEventDto>(request);

        var calendarEvent = await _createCalendarEventUseCaseManager.Execute(dto, token);

        var response = _mapper.Map<CalendarEventResponse>(calendarEvent);

        return Ok(response);
    }

    /// <summary>
    /// Получить события календаря текущего пользователя
    /// </summary>
    [HttpGet("events")]
    public async Task<IActionResult> GetEvents(
        [FromQuery] DateTimeOffset? from,
        [FromQuery] DateTimeOffset? to,
        CancellationToken token)
    {
        // Без from/to — все события, как раньше; с ними — только пересекающиеся с окном не длиннее 400 дней
        CalendarEventRange? range = null;
        if (from is not null || to is not null)
        {
            if (from is null || to is null || to <= from || to - from > CalendarEventRange.MaxLength)
            {
                throw new BusinessException(ErrorCodes.CalendarRangeInvalid,
                    "Укажите from и to: конец позже начала, окно не длиннее 400 дней");
            }

            range = new CalendarEventRange(from.Value.ToUniversalTime(), to.Value.ToUniversalTime());
        }

        var events = await _getCalendarEventsUseCaseManager.Execute(range, token);
        var response = _mapper.Map<IReadOnlyCollection<CalendarEventResponse>>(events);

        return Ok(response);
    }

    /// <summary>
    /// Сроки сдачи работ, доступных текущему пользователю (С11): появляются в календаре сами, без событий вручную.
    /// Окно [from; to) не длиннее 400 дней; без границ — от двух месяцев назад до полугода вперёд
    /// </summary>
    [HttpGet("deadlines")]
    public async Task<IActionResult> GetDeadlines(
        [FromQuery] DateTimeOffset? from,
        [FromQuery] DateTimeOffset? to,
        [FromServices] Application.Abstractions.Services.Laboratories.Contracts.ILaboratoryService laboratories,
        CancellationToken token)
        => Ok(await laboratories.GetDeadlinesAsync(from, to, token));

    /// <summary>
    /// Удалить событие календаря
    /// </summary>
    [HttpDelete("event/{id:guid}")]
    [Authorize(Roles = AuthRoleNames.Teacher + "," + AuthRoleNames.AdminOrSuperAdmin)]
    public async Task<IActionResult> DeleteEvent(Guid id, CancellationToken token)
    {
        var currentUser = _jwtService.GetCurrentUser();
        var isAdmin = currentUser.Role is Domain.User.Enums.UserRole.Admin or Domain.User.Enums.UserRole.SuperAdmin;
        await _calendarEventService.DeleteAsync(id, currentUser.UserId, isAdmin, token);
        return NoContent();
    }
}