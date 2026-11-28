using Application.Abstractions.Services.Auth;
using Application.Abstractions.Services.Auth.Contracts;
using Application.Abstractions.Services.Avatars;
using Application.Abstractions.Services.Avatars.Contracts;
using Application.Abstractions.Services.Calendar;
using Application.Abstractions.Services.Calendar.Contracts;
using Application.Abstractions.Services.Groups;
using Application.Abstractions.Services.Groups.Contracts;
using Application.Abstractions.Services.User;
using Application.Abstractions.Services.UserProfiles;
using Application.Abstractions.Services.UserProfiles.Contracts;
using Application.Abstractions.Services.User.Contracts;
using Application.Abstractions.Services.Laboratories;
using Application.Abstractions.Services.Laboratories.Contracts;
using Application.Abstractions.Services.Posts;
using Application.Abstractions.Services.Posts.Contracts;
using Application.Abstractions.Services.Questions;
using Application.Abstractions.Services.Questions.Contracts;
using Application.Abstractions.UseCases.Auth.Contracts;
using Application.Abstractions.UseCases.Auth;
using Application.Abstractions.UseCases.Auth.Register;
using Application.Abstractions.UseCases.Calendar;
using Application.Abstractions.UseCases.Calendar.Contracts;
using Application.Abstractions.UseCases.User;
using Application.Abstractions.UseCases.User.Contracts;
using Application.Features.Auth.Login;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Application;

/// <summary>
/// Extension Application слоя
/// </summary>
public static class ApplicationStartUp
{
    /// <summary>
    /// Подключение Application слоя
    /// </summary>
    public static void AddApplication(this IServiceCollection services)
    {
        services.AddScoped<ICreateUserUseCaseManager, CreateUserUseCaseManager>();
        services.AddScoped<IUpdateUserUseCaseManager, UpdateUserUseCaseManager>();
        services.AddScoped<IDeleteUserUseCaseManager, DeleteUserUseCaseManager>();
        services.AddScoped<IGetUserUseCaseManager, GetUserUseCaseManager>();
        services.AddScoped<IChangePasswordUseCaseManager, ChangePasswordUseCaseManager>();

        services.AddScoped<ICreateUserService, CreateUserService>();
        services.AddScoped<IUpdateUserService, UpdateUserService>();
        services.AddScoped<IDeleteUserService, DeleteUserService>();
        services.AddScoped<IGetUserService, GetUserService>();

        services.AddScoped<ICreateCalendarEventUseCaseManager, CreateCalendarEventUseCaseManager>();
        services.AddScoped<IGetCalendarEventsUseCaseManager, GetCalendarEventsUseCaseManager>();

        services.AddScoped<ICalendarEventService, CalendarEventService>();
        services.AddHostedService<CalendarNotificationHostedService>();

        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton(PasswordAttemptPolicy.Default);
        services.AddScoped<IPasswordAttemptLimiter, PasswordAttemptLimiter>();

        services.AddScoped<IRegisterUseCaseManager, RegisterUseCaseManager>();
        services.AddScoped<ILoginUseCaseManager, LoginUseCaseManager>();
        services.AddScoped<IRefreshSessionUseCaseManager, RefreshSessionUseCaseManager>();
        services.AddScoped<ILaboratoryService, LaboratoryService>();
        services.AddScoped<ILaboratoryFlagHashService, LaboratoryFlagHashService>();
        services.AddScoped<IGroupService, GroupService>();
        services.AddSingleton<IAvatarImageProcessor, AvatarImageProcessor>();
        services.AddScoped<IUserAvatarService, UserAvatarService>();
        services.AddScoped<IUserProfileService, UserProfileService>();
        services.AddScoped<IPostService, PostService>();
        services.AddScoped<IQuestionService, QuestionService>();
    }
}
