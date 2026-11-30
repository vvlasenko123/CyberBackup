using Application.Abstractions.Services.Auth.Contracts;
using Application.Abstractions.Services.Avatars.Contracts;
using Application.Abstractions.Services.Calendar;
using Application.Abstractions.Services.Calendar.Contracts;
using Application.Abstractions.Services.Groups.Contracts;
using Application.Abstractions.Services.Laboratories.Contracts;
using Application.Abstractions.Services.Posts.Contracts;
using Application.Abstractions.Services.Questions.Contracts;
using Domain.Repositories;
using Infrastructure.Mail;
using Application.Abstractions.Services.Mail;
using Infrastructure.Auth.Options;
using Infrastructure.Auth.Services;
using Infrastructure.Database.Migrations.Contracts;
using Infrastructure.Migrations;
using Infrastructure.Options.Configuration.Public;
using Infrastructure.Repositories;
using Infrastructure.Seeds;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Security.Auth.Admin.Options;

namespace Infrastructure;

/// <summary>
/// Extension инфраструктурного слоя
/// </summary>
public static class InfrastructureStartUp
{
    /// <summary>
    /// Подключение инфраструктурного слоя
    /// </summary>
    public static void AddInfrastructure(this IServiceCollection services)
    {
        #region options
        services.AddOptions<SmtpOptions>().BindConfigurationOptions();
        services.AddScoped<IEmailSender, SmtpEmailSender>();
        services.AddOptions<JwtOptions>().BindConfigurationOptions();
        services.AddOptions<RefreshTokenOptions>().BindConfigurationOptions();
        services.AddOptions<AuthTokenOptions>().BindConfigurationOptions();
        services.AddOptions<PasswordHashOptions>().BindConfigurationOptions();
        services.AddOptions<SuperAdminOptions>().BindConfigurationOptions();
        #endregion

        #region migrations
        services.AddTransient<IDatabaseMigration, CreateGroups_202604301230>();
        services.AddTransient<IDatabaseMigration, CreateUsers_202604301231>();
        services.AddTransient<IDatabaseMigration, CreateUserGroups_202604301231>();
        services.AddTransient<IDatabaseMigration, CreateRefreshTokens_202605030001>();
        services.AddTransient<IDatabaseMigration, CreateZLaboratories_202605130001>();
        services.AddTransient<IDatabaseMigration, AddLaboratoryOwners_202605140001>();
        services.AddTransient<IDatabaseMigration, CreateTeacherGroupsAndLaboratoryProgress_202605210001>();
        services.AddTransient<IDatabaseMigration, CreateCalendarEvents_202605150001>();
        services.AddTransient<IDatabaseMigration, CreateNotifications_202605150002>();
        services.AddTransient<IDatabaseMigration, AddEventTypeToCalendarEvents_202605210001>();
        services.AddTransient<IDatabaseMigration, CreatePosts_202605270001>();
        services.AddTransient<IDatabaseMigration, CreateQuestions_202605270002>();
        services.AddTransient<IDatabaseMigration, UpdateQuestionRepliesForChat_202605280001>();
        services.AddTransient<IDatabaseMigration, AddDeadlineToLaboratories_202605310001>();
        services.AddTransient<IDatabaseMigration, AddAttendanceLessons_202606100001>();
        services.AddTransient<IDatabaseMigration, AddQuestionAttachments_202610140001>();
        services.AddTransient<IDatabaseMigration, AddAvatarToUsers_202610230001>();
        services.AddTransient<IDatabaseMigration, AddContactsToUsers_202610230002>();
        services.AddTransient<IDatabaseMigration, AddLaboratoryGroups_202610310001>();
        services.AddTransient<IDatabaseMigration, AddLaboratoryReadIndexes_202611140001>();
        services.AddTransient<IDatabaseMigration, AddLoginAttempts_202611210001>();
        #endregion

        #region repositories
        services.AddScoped<IUserRepository, UserRepository>();
        services.AddScoped<IRefreshTokenRepository, RefreshTokenRepository>();
        services.AddScoped<ILoginAttemptRepository, LoginAttemptRepository>();
        services.AddScoped<ICalendarEventRepository, CalendarEventRepository>();
        services.AddScoped<INotificationRepository, NotificationRepository>();
        services.AddScoped<ILaboratoryRepository, LaboratoryRepository>();
        services.AddScoped<ILaboratoryReportFileStorage, LaboratoryReportFileStorage>();
        services.AddScoped<IGroupRepository, GroupRepository>();
        services.AddScoped<IPostRepository, PostRepository>();
        services.AddScoped<IQuestionRepository, QuestionRepository>();
        services.AddScoped<IQuestionAttachmentStorage, QuestionAttachmentStorage>();
        services.AddScoped<IUserAvatarStorage, UserAvatarStorage>();
        #endregion

        #region auth
        services.AddHttpContextAccessor();
        services.AddScoped<IPasswordHashService, BcryptPasswordHashService>();
        services.AddScoped<IJwtService, JwtService>();
        services.AddScoped<IRefreshTokenService, RefreshTokenService>();
        services.AddSingleton<IAuthTokenDefaultsService, AuthTokenDefaultsService>();
        #endregion

        #region seeds
        services.AddHostedService<SuperAdminSeedHostedService>();
        #endregion

        #region notify
        services.AddSignalR();
        services.AddSingleton<IUserIdProvider, JwtSubUserIdProvider>();
        services.AddScoped<INotificationPushService, SignalRNotificationPushService>();
        #endregion
    }
}
