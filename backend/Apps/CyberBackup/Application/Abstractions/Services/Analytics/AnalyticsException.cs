using Infrastructure.Exceptions.Base;

namespace Application.Abstractions.Services.Analytics;

/// <summary>Бизнес-ошибка аналитики.</summary>
public sealed class AnalyticsException(string code, string message) : BaseException(message, code);
