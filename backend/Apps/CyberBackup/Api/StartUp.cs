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
using Application.Abstractions.Services.Calendar.Hubs;
using Infrastucture.S3;
using Api.Services.Laboratories;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;
using Api.Services.Avatars;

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
        services.Configure<ApiBehaviorOptions>(options =>
        {
            options.SuppressMapClientErrors = true;
            options.InvalidModelStateResponseFactory = _ =>
                new BadRequestObjectResult(ApiErrors.FromStatus(StatusCodes.Status400BadRequest));
        });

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

        services.AddCyberJwtAuthentication();

        services.AddCyberMapper(assemblies: Assembly.GetExecutingAssembly());
        services.AddMinioStorage();
        services.AddCore();
        services.AddApplication();
        services.AddHttpContextAccessor();
        services.AddScoped<ILaboratoryReportUploadRequestFactory, LaboratoryReportUploadRequestFactory>();
        services.AddScoped<IAvatarUploadRequestFactory, AvatarUploadRequestFactory>();
    }

    /// <summary>
    /// Конфигурация приложения
    /// </summary>
    public void Configure(IApplicationBuilder app)
    {
        app.UseExceptionHandler(new ExceptionHandlerOptions
        {
            ExceptionHandler = ApiErrors.HandleExceptionAsync,
            AllowStatusCode404Response = true,
            SuppressDiagnosticsCallback = context => ApiErrors.FromException(context.Exception).Status < 500
        });

        app.UseRouting();
        app.UseCyberCors();
        app.UseStatusCodePages(context =>
        {
            var response = context.HttpContext.Response;
            return response.WriteAsJsonAsync(ApiErrors.FromStatus(response.StatusCode), context.HttpContext.RequestAborted);
        });

        if (Environment.IsDevelopment())
        {
            app.UseSwaggerDocumentation("CyberBackupApi");
        }
        
        app.UseAuthentication();
        app.UseAuthorization();

        app.UseEndpoints(endpoints =>
        {
            endpoints.MapControllers();
            endpoints.MapCyberHealthChecks();
            endpoints.MapHub<NotificationHub>("/notification-hub");
        });
    }
}
