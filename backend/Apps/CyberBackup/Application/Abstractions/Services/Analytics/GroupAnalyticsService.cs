using Application.Abstractions.Services.Analytics.Contracts;
using Application.Abstractions.Services.Auth.Contracts;
using Application.DTO.Analytics;
using Domain.User.Enums;
using Infrastructure.Exceptions;

namespace Application.Abstractions.Services.Analytics;

/// <inheritdoc />
public sealed class GroupAnalyticsService(
    IGroupAnalyticsRepository repository,
    IJwtService jwtService,
    TimeProvider time) : IGroupAnalyticsService
{
    /// <summary>Период по умолчанию — 12 недель по сегодняшний день включительно.</summary>
    public const int DefaultPeriodDays = 84;

    /// <summary>Наибольший период — 53 недели: не больше 54 точек на графике и ограниченный объём выборки.</summary>
    public const int MaxPeriodDays = 371;

    private static readonly DateOnly MinDate = new(2000, 1, 1);
    private static readonly DateOnly MaxDate = new(2100, 12, 31);

    /// <inheritdoc />
    public async Task<GroupAnalyticsResponse> GetGroupAnalyticsAsync(
        Guid groupId,
        GetGroupAnalyticsRequest request,
        CancellationToken cancellationToken)
    {
        var period = NormalizePeriod(request, DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime));
        var user = jwtService.GetCurrentUser();
        var isAdmin = user.Role is UserRole.Admin or UserRole.SuperAdmin;

        var result = await repository.GetGroupAnalyticsAsync(groupId, period, user.UserId, isAdmin, cancellationToken)
                     ?? throw new AnalyticsException(ErrorCodes.GroupNotFound, "Группа не найдена");

        return result;
    }

    /// <summary>
    /// Подставляет период по умолчанию (конец — сегодня, начало — за 12 недель до конца) и проверяет границы.
    /// </summary>
    public static AnalyticsPeriod NormalizePeriod(GetGroupAnalyticsRequest request, DateOnly today)
    {
        var to = request.To ?? today;
        var from = request.From ?? to.AddDays(-(DefaultPeriodDays - 1));

        if (from < MinDate || to > MaxDate)
        {
            throw new AnalyticsException(ErrorCodes.AnalyticsPeriodInvalid, "Выберите даты с 2000 по 2100 год");
        }

        if (from > to)
        {
            throw new AnalyticsException(ErrorCodes.AnalyticsPeriodInvalid, "Начало периода позже его конца");
        }

        if (to.DayNumber - from.DayNumber + 1 > MaxPeriodDays)
        {
            throw new AnalyticsException(ErrorCodes.AnalyticsPeriodInvalid, "Период не может быть длиннее 53 недель");
        }

        return new AnalyticsPeriod(from, to);
    }
}
