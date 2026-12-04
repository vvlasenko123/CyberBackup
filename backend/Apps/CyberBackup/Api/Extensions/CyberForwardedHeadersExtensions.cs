using System.Net;
using Infrastructure.Options.Configuration.Public;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Options;

namespace Api.Extensions;

/// <summary>
/// Доверенные обратные прокси (секция <c>TrustedProxyOptions</c>). В production API стоит за прокси (nginx фронта
/// или внешний TLS-прокси), и без этих настроек все клиенты видны с адреса прокси: лимиты по IP (регистрация,
/// восстановление пароля, проверка ссылок) становятся общими на всех. Заголовки <c>X-Forwarded-For</c> и
/// <c>X-Forwarded-Proto</c> принимаются только от адресов из списков; остальным клиентам подделать адрес нельзя
/// </summary>
public sealed class TrustedProxyOptions : IValidateOptions<TrustedProxyOptions>
{
    /// <summary>
    /// Сети по умолчанию, если списки не заданы: loopback и диапазон сетей Docker (bridge и сети compose,
    /// включая шлюз, через который приходит опубликованный порт)
    /// </summary>
    public static readonly IReadOnlyList<string> DefaultNetworks = ["127.0.0.0/8", "::1/128", "172.16.0.0/12"];

    /// <summary>Принимать заголовки прокси. <c>false</c> — адрес клиента всегда берётся из соединения</summary>
    public bool Enabled { get; init; } = true;

    /// <summary>Отдельные адреса прокси (<c>TrustedProxyOptions__KnownProxies__0=10.0.0.5</c>)</summary>
    public string[] KnownProxies { get; init; } = [];

    /// <summary>Сети прокси в CIDR (<c>TrustedProxyOptions__KnownNetworks__0=10.0.0.0/24</c>). Если пусты оба
    /// списка, действуют <see cref="DefaultNetworks"/></summary>
    public string[] KnownNetworks { get; init; } = [];

    /// <summary>Сколько прокси подряд можно пройти (внешний TLS-прокси + nginx фронта = 2)</summary>
    public int ForwardLimit { get; init; } = 2;

    /// <summary>Заданные адреса прокси без пустых значений (пустая переменная окружения compose = не задано)</summary>
    public IReadOnlyList<string> EffectiveProxies => KnownProxies.Where(x => !string.IsNullOrWhiteSpace(x)).ToList();

    /// <summary>Действующие сети: заданные или сети по умолчанию</summary>
    public IReadOnlyList<string> EffectiveNetworks
    {
        get
        {
            var networks = KnownNetworks.Where(x => !string.IsNullOrWhiteSpace(x)).ToList();
            return networks.Count == 0 && EffectiveProxies.Count == 0 ? DefaultNetworks : networks;
        }
    }

    /// <inheritdoc />
    public ValidateOptionsResult Validate(string? name, TrustedProxyOptions options)
    {
        if (options.ForwardLimit is < 1 or > 10)
        {
            return ValidateOptionsResult.Fail("TrustedProxyOptions__ForwardLimit: от 1 до 10.");
        }

        foreach (var proxy in options.EffectiveProxies)
        {
            if (!IPAddress.TryParse(proxy?.Trim(), out _))
            {
                return ValidateOptionsResult.Fail($"TrustedProxyOptions__KnownProxies: «{proxy}» — не IP-адрес.");
            }
        }

        foreach (var network in options.EffectiveNetworks)
        {
            if (!System.Net.IPNetwork.TryParse(network?.Trim(), out var parsed))
            {
                return ValidateOptionsResult.Fail($"TrustedProxyOptions__KnownNetworks: «{network}» — не сеть CIDR.");
            }

            // Доверие всему интернету позволило бы любому клиенту подставить чужой адрес и обойти лимиты
            if (parsed.PrefixLength == 0)
            {
                return ValidateOptionsResult.Fail("TrustedProxyOptions__KnownNetworks: доверять всем адресам нельзя.");
            }
        }

        return ValidateOptionsResult.Success;
    }
}

/// <summary>
/// Подключение заголовков прокси до ограничения частоты и аутентификации
/// </summary>
public static class CyberForwardedHeadersExtensions
{
    /// <summary>
    /// Зарегистрировать <see cref="TrustedProxyOptions"/> и настроить <see cref="ForwardedHeadersOptions"/>
    /// </summary>
    public static IServiceCollection AddCyberForwardedHeaders(this IServiceCollection services)
    {
        services.AddSingleton<ForwardedHeadersRegistered>();
        services.AddOptions<TrustedProxyOptions>().BindConfigurationOptions();
        services.AddOptions<ForwardedHeadersOptions>()
            .Configure<IOptions<TrustedProxyOptions>>((options, trusted) => Apply(options, trusted.Value));

        return services;
    }

    /// <summary>
    /// Заменить адрес клиента и схему значениями от доверенного прокси. Хосты, которые не вызывали
    /// <see cref="AddCyberForwardedHeaders"/> (часть тестовых), работают без этого
    /// </summary>
    public static IApplicationBuilder UseCyberForwardedHeaders(this IApplicationBuilder app)
    {
        return app.ApplicationServices.GetService<ForwardedHeadersRegistered>() is null
            ? app
            : app.UseForwardedHeaders();
    }

    /// <summary>
    /// Перенести доверенные прокси в настройки middleware
    /// </summary>
    public static void Apply(ForwardedHeadersOptions options, TrustedProxyOptions trusted)
    {
        // По умолчанию ASP.NET доверяет loopback; списки заменяются целиком, чтобы действовали только настройки
        options.KnownProxies.Clear();
        options.KnownIPNetworks.Clear();

        if (!trusted.Enabled)
        {
            options.ForwardedHeaders = ForwardedHeaders.None;
            return;
        }

        // Host не принимается: ссылки и редиректы не должны зависеть от заголовков клиента
        options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        options.ForwardLimit = trusted.ForwardLimit;

        foreach (var proxy in trusted.EffectiveProxies)
        {
            options.KnownProxies.Add(IPAddress.Parse(proxy.Trim()));
        }

        foreach (var network in trusted.EffectiveNetworks)
        {
            options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(network.Trim()));
        }
    }

    private sealed class ForwardedHeadersRegistered;
}
