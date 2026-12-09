using Application.Abstractions.Services.Auth.Contracts;
using Application.Abstractions.Services.Avatars.Contracts;
using Application.Abstractions.Services.Analytics.Contracts;
using Application.Abstractions.Services.Calendar;
using Application.Abstractions.Services.Calendar.Contracts;
using Application.Abstractions.Services.Forum.Contracts;
using Application.Abstractions.Services.Groups.Contracts;
using Application.Abstractions.Services.Laboratories;
using Application.Abstractions.Services.Laboratories.Contracts;
using Application.Abstractions.Services.Laboratories.GradebookExport;
using Application.Abstractions.Services.Posts.Contracts;
using Application.Abstractions.Services.Questions.Contracts;
using Domain.Repositories;
using Infrastructure.Mail;
using Application.Abstractions.Services.Mail;
using Application.Abstractions.Services.Auth;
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
        services.AddOptions<EmailOutboxOptions>().BindConfigurationOptions();
        services.AddOptions<AccountEmailOptions>().BindConfigurationOptions();
        services.AddOptions<AuthHousekeepingOptions>().BindConfigurationOptions();
        services.AddOptions<JwtOptions>().BindConfigurationOptions();
        services.AddOptions<RefreshTokenOptions>().BindConfigurationOptions();
        services.AddOptions<AuthTokenOptions>().BindConfigurationOptions();
        services.AddOptions<PasswordHashOptions>().BindConfigurationOptions();
        services.AddOptions<SuperAdminOptions>().BindConfigurationOptions();
        services.AddOptions<FlagAttemptOptions>().BindConfigurationOptions();
        services.AddOptions<CalendarOptions>().BindConfigurationOptions();
        services.AddOptions<PersonalFlagOptions>().BindConfigurationOptions();
        services.AddOptions<GradebookExportOptions>().BindConfigurationOptions();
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
        services.AddTransient<IDatabaseMigration, AddAboutToUsers_202611300015>();
        services.AddTransient<IDatabaseMigration, AddActiveRefreshTokensIndex_202612010601>();
        services.AddTransient<IDatabaseMigration, AddFlagAttemptWindowIndex_202611301901>();
        services.AddTransient<IDatabaseMigration, AddPersonalFlags_202612011801>();
        services.AddTransient<IDatabaseMigration, AddEmailConfirmationToUsers_202612012001>();
        services.AddTransient<IDatabaseMigration, CreateUserActionTokens_202612012002>();
        services.AddTransient<IDatabaseMigration, CreateEmailOutbox_202612012003>();
        services.AddTransient<IDatabaseMigration, CreateRateLimitCounters_202612012004>();
        services.AddTransient<IDatabaseMigration, AddRefreshTokenExpiryIndex_202612012005>();
        services.AddTransient<IDatabaseMigration, AddGroupAnalyticsIndexes_202612012201>();
        services.AddTransient<IDatabaseMigration, CreateForum_202612012301>();
        services.AddTransient<IDatabaseMigration, AddForumTitleSearchIndex_202612012302>();
        services.AddTransient<IDatabaseMigration, AddLaboratoryCopyAndArchive_202612022101>();
        services.AddTransient<IDatabaseMigration, AddQuestionMessageRequests_202612022201>();
        services.AddTransient<IDatabaseMigration, AddUserGroupsUniqueMembership_202612030101>();
        services.AddTransient<IDatabaseMigration, AddListPagingIndexes_202612030102>();
        services.AddTransient<IDatabaseMigration, AddNotificationAndReportQueueIndexes_202612030103>();
        services.AddTransient<IDatabaseMigration, AddQuestionLaboratoryId_202612041201>();
        services.AddTransient<IDatabaseMigration, AddLaboratoryDeadlineIndex_202612041202>();
        services.AddTransient<IDatabaseMigration, AddLaboratoryManuals_202612090001>();
        #endregion

        #region repositories
        services.AddScoped<IUserRepository, UserRepository>();
        services.AddScoped<IRefreshTokenRepository, RefreshTokenRepository>();
        services.AddScoped<ILoginAttemptRepository, LoginAttemptRepository>();
        services.AddScoped<ICalendarEventRepository, CalendarEventRepository>();
        services.AddScoped<INotificationRepository, NotificationRepository>();
        services.AddScoped<ILaboratoryRepository, LaboratoryRepository>();
        services.AddScoped<ILaboratoryLifecycleRepository, LaboratoryLifecycleRepository>();
        services.AddScoped<ILaboratoryReportFileStorage, LaboratoryReportFileStorage>();
        services.AddScoped<ILaboratoryManualRepository, LaboratoryManualRepository>();
        services.AddScoped<ILaboratoryManualStorage, LaboratoryManualStorage>();
        services.AddScoped<IGroupRepository, GroupRepository>();
        services.AddScoped<IGroupAnalyticsRepository, GroupAnalyticsRepository>();
        services.AddScoped<IPostRepository, PostRepository>();
        services.AddScoped<IQuestionRepository, QuestionRepository>();
        services.AddScoped<IQuestionAttachmentStorage, QuestionAttachmentStorage>();
        services.AddScoped<IUserAvatarStorage, UserAvatarStorage>();
        services.AddScoped<IUserActionTokenRepository, UserActionTokenRepository>();
        services.AddScoped<IEmailOutboxRepository, EmailOutboxRepository>();
        services.AddScoped<IRateLimitCounterRepository, RateLimitCounterRepository>();
        services.AddScoped<IAuthHousekeepingRepository, AuthHousekeepingRepository>();
        services.AddScoped<IForumRepository, ForumRepository>();
        #endregion

        #region auth
        services.AddHttpContextAccessor();
        services.AddScoped<IPasswordHashService, BcryptPasswordHashService>();
        services.AddScoped<IJwtService, JwtService>();
        services.AddScoped<IRefreshTokenService, RefreshTokenService>();
        services.AddSingleton<IAuthTokenDefaultsService, AuthTokenDefaultsService>();
        #endregion

        #region mail
        services.AddHostedService<EmailOutboxWorker>();
        services.AddHostedService<AuthHousekeepingWorker>();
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
