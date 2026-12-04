using Api.Auth;
using Application.Abstractions.Services.Auth;
using Infrastructure.Mail;
using Infrastructure.Options.Configuration.Public;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Tests.Support;
using Xunit;

namespace Tests;

/// <summary>
/// Адрес ссылок в письмах в Production (EXTRA-SEC): с включённой почтой localhost или http не запускаются,
/// без почты — только предупреждение, чтобы деплой без SMTP не падал
/// </summary>
public sealed class ProductionConfigurationTests
{
    [Theory]
    [InlineData("https://neolab.example.ru", null)]
    [InlineData("https://neolab.example.ru/", null)]
    [InlineData("http://localhost:5173", "указывает на локальную машину")]
    [InlineData("https://localhost", "указывает на локальную машину")]
    [InlineData("http://127.0.0.1", "указывает на локальную машину")]
    [InlineData("http://[::1]:8080", "указывает на локальную машину")]
    [InlineData("http://neolab.example.ru", "не HTTPS: токен из ссылки ушёл бы открытым текстом")]
    [InlineData("", "не задан")]
    public void Public_url_problems_are_named(string url, string? problem)
    {
        Assert.Equal(problem, AccountEmailProductionValidator.Problem(url));
    }

    [Theory]
    [InlineData("Production", true, "http://localhost:5173", false)]
    [InlineData("Production", true, "http://neolab.example.ru", false)]
    [InlineData("Production", true, "https://neolab.example.ru", true)]
    [InlineData("Production", false, "http://localhost:5173", true)]
    [InlineData("Development", true, "http://localhost:5173", true)]
    [InlineData("Testing", true, "http://localhost:5173", true)]
    public void Start_fails_only_when_mail_would_carry_a_broken_link(string environment, bool smtp, string url, bool starts)
    {
        var logger = new ListLogger<AccountEmailProductionValidator>();
        var validator = new AccountEmailProductionValidator(new Env(environment),
            Options.Create(new SmtpOptions { Enabled = smtp }), logger);

        var result = validator.Validate(null, new AccountEmailOptions { PublicAppUrl = url });

        Assert.Equal(starts, result.Succeeded);
        if (!starts)
        {
            Assert.Contains("AccountEmailOptions__PublicAppUrl", result.FailureMessage);
            Assert.Contains("PUBLIC_APP_URL", result.FailureMessage);
        }

        var warned = environment == "Production" && !smtp;
        Assert.Equal(warned, logger.Entries.Any(x => x.Level == LogLevel.Warning));
    }

    [Fact]
    public void Default_url_in_production_with_mail_stops_the_host_on_options_validation()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["SmtpOptions:Enabled"] = "true" })
            .Build();
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddLogging();
        services.AddSingleton<IHostEnvironment>(new Env("Production"));
        services.AddOptions<SmtpOptions>().Bind(configuration.GetSection(nameof(SmtpOptions)));
        services.AddOptions<AccountEmailOptions>().BindConfigurationOptions();
        services.AddSingleton<IValidateOptions<AccountEmailOptions>, AccountEmailProductionValidator>();
        using var provider = services.BuildServiceProvider();

        var error = Assert.Throws<OptionsValidationException>(
            () => provider.GetRequiredService<IOptions<AccountEmailOptions>>().Value);
        Assert.Contains("http://localhost:5173", error.Message);
    }

    private sealed class Env(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;
        public string ApplicationName { get; set; } = "Api";
        public string ContentRootPath { get; set; } = "/";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
