using System.Reflection;
using Application;
using Infrastructure;
using Infrastructure.AutoMapper;
using Infrastructure.Core;
using Infrastructure.Core.Controllers;
using Infrastructure.Database;
using Infrastructure.Swagger;
using Security.Host.Cors;
using Api.Auth;
using Api.Errors;
using Api.Extensions;
using Api.Health;
using Api.Observability;
using Application.Abstractions.Services.Calendar.Hubs;
using Infrastucture.S3;
using Api.Services.Laboratories;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.Extensions.Options;
using Api.Services.Avatars;
using Application.Abstractions.Services.Auth;
using Application.Abstractions.Services.Mail;

namespace Api;

/// <summary>
/// Класс настройки сервиса
/// </summary>
public class StartUp
{
    private IWebHostEnvironment Environment { get; }

    private IConfiguration Configuration { get; }

    public StartUp(IWebHostEnvironment env, IConfiguration configuration)
    {
        Environment = env;
        Configuration = configuration;
    }

    /// <summary>
    /// Конфигурация сервисов
    /// </summary>
    public void ConfigureServices(IServiceCollection services)
    {
        services.AddCyberControllers();
        services.AddCyberApiErrors();

        services.AddCyberCors();

        services.AddReadinessChecks();

        if (Environment.IsDevelopment())
        {
            services.AddSwaggerDocumentation(apiName: "CyberBackup", version: "v1");
        }

        services.AddPostgres();
        services.AddInfrastructure();

        services.AddSingleton<ICookieManager, ChunkingCookieManager>();
        services.AddScoped<AppendLoginCookiesFilter>();
        services.AddOptions<AuthCookieOptions>().BindConfiguration(nameof(AuthCookieOptions)).ValidateOnStart();
        services.AddSingleton<IValidateOptions<AuthCookieOptions>, AuthCookieOptionsValidator>();
        services.AddSingleton<IValidateOptions<AccountEmailOptions>, AccountEmailProductionValidator>();
        services.AddSingleton<IValidateOptions<EmailOutboxOptions>, EmailOutboxProductionValidator>();

        services.AddCyberJwtAuthentication();
        services.AddCyberForwardedHeaders();
        services.AddCyberRateLimiting();

        services.AddCyberMapper(assemblies: Assembly.GetExecutingAssembly());
        services.AddMinioStorage();
        services.AddCore();
        services.AddApplication();
        services.AddHttpContextAccessor();
        services.AddScoped<ILaboratoryReportUploadRequestFactory, LaboratoryReportUploadRequestFactory>();
        services.AddScoped<IAvatarUploadRequestFactory, AvatarUploadRequestFactory>();
        services.AddCyberObservability(Configuration, Environment);
    }

    /// <summary>
    /// Конфигурация приложения
    /// </summary>
    public void Configure(IApplicationBuilder app)
    {
        // Первым: адрес клиента от доверенного прокси нужен лимитам по IP, журналам и аутентификации
        app.UseCyberForwardedHeaders();
        app.UseApiExceptionHandler();

        app.UseRouting();
        app.UseCyberCors();
        app.UseCyberApiStatusCodePages();

        if (Environment.IsDevelopment())
        {
            app.UseSwaggerDocumentation("CyberBackupApi");
        }
        
        app.UseAuthentication();
        app.UseAuthorization();
        app.UseCyberRateLimiting();

        app.UseEndpoints(endpoints =>
        {
            endpoints.MapControllers();
            endpoints.MapCyberHealthChecks();
            endpoints.MapHub<NotificationHub>("/notification-hub");
        });
    }
}
