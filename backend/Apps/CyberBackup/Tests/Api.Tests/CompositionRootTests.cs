using Api;
using Application;
using Application.Abstractions.Services.Laboratories.Contracts;
using Application.Abstractions.UseCases.Auth.Contracts;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace Api.Tests;

/// <summary>
/// Настоящий корень композиции (<c>StartUp.ConfigureServices</c> → <c>AddInfrastructure</c>, <c>AddApplication</c>):
/// у каждой регистрации есть все зависимости и нет scoped-зависимостей у singleton (CB-7).
/// Хост только собирается, не запускается: миграции, рассылки и подключения к БД и MinIO не трогаются.
/// </summary>
public sealed class CompositionRootTests
{
    [Fact]
    public void Every_application_service_resolves_from_the_real_registrations()
    {
        var services = new List<ServiceDescriptor>();
        using var host = BuildHost(services);
        var application = typeof(ApplicationStartUp).Assembly;
        var failures = new List<string>();
        var resolved = 0;

        using var scope = host.Services.CreateScope();
        foreach (var serviceType in services
                     .Where(x => x.ServiceType.Assembly == application || x.ImplementationType?.Assembly == application)
                     .Select(x => x.ServiceType)
                     .Where(x => !x.ContainsGenericParameters && x != typeof(IHostedService))
                     .Distinct())
        {
            try
            {
                Assert.NotEmpty(scope.ServiceProvider.GetServices(serviceType));
                resolved++;
            }
            catch (Exception exception)
            {
                failures.Add($"{serviceType.FullName}: {exception.GetType().Name}: {exception.Message}");
            }
        }

        // Фоновые службы Application создаются так же, как их создаст хост (без запуска);
        // чужие IHostedService (сид суперадмина, миграции) требуют настроек стенда и здесь не нужны
        foreach (var worker in services
                     .Where(x => x.ServiceType == typeof(IHostedService) && x.ImplementationType?.Assembly == application)
                     .Select(x => x.ImplementationType!))
        {
            try
            {
                Assert.NotNull(ActivatorUtilities.CreateInstance(scope.ServiceProvider, worker));
                resolved++;
            }
            catch (Exception exception)
            {
                failures.Add($"{worker.FullName}: {exception.GetType().Name}: {exception.Message}");
            }
        }

        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
        // Защита от «пустого» прохода: в ApplicationStartUp зарегистрированы десятки сервисов и use case managers
        Assert.True(resolved >= 30, $"разрешено только {resolved} сервисов Application");
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<ILaboratoryService>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<ILoginUseCaseManager>());
    }

    private static IHost BuildHost(List<ServiceDescriptor> registrations) =>
        new HostBuilder()
            .UseEnvironment("Testing")
            // Значения только для конструкторов: подключение к БД открывается лениво, хост не запускается
            .ConfigureAppConfiguration(config => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["PostgresOptions:ConnectionString"] = "Host=127.0.0.1;Database=composition_root;Username=none;Password=none",
                ["JwtOptions:Issuer"] = "composition-root",
                ["JwtOptions:Audience"] = "composition-root",
                ["JwtOptions:SigningKey"] = new string('c', 64),
                ["MinioOptions:Endpoint"] = "127.0.0.1:9000",
                ["MinioOptions:AccessKey"] = "composition-root",
                ["MinioOptions:SecretKey"] = "composition-root",
                ["MinioOptions:BucketName"] = "composition-root",
                ["PasswordHashOptions:Pepper"] = Convert.ToBase64String(new byte[32]),
                ["AuthTokenOptions:ClientId"] = "web",
                ["AuthTokenOptions:Scopes:0"] = "api"
            }))
            .UseDefaultServiceProvider(options =>
            {
                options.ValidateOnBuild = true;
                options.ValidateScopes = true;
            })
            .ConfigureWebHost(web => web.UseTestServer().UseStartup<StartUp>())
            .ConfigureServices(services => registrations.AddRange(services))
            .Build();
}
