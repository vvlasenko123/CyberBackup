using Application.Abstractions.Services.Auth.Contracts;
using Application.Abstractions.Services.Calendar.Contracts;
using Application.Abstractions.Services.Groups.Contracts;
using Application.Abstractions.Services.Laboratories;
using Application.Abstractions.Services.Laboratories.Contracts;
using Application.Abstractions.Services.Posts.Contracts;
using Application.DTO.Auth;
using Application.DTO.Calendar;
using Application.DTO.Groups;
using Domain.Calendar;
using Domain.Repositories;
using Domain.User.Enums;
using Microsoft.Extensions.Options;
using Moq;

namespace Api.Tests.Support;

/// <summary>
/// Настоящий <see cref="LaboratoryService"/> с Moq-хранилищами (CB-7). Права второго уровня (владение) решает SQL,
/// поэтому тесты проверяют, что сервис передаёт в репозиторий текущего пользователя и признак администратора,
/// валидирует вход до любых записей и уведомляет нужных людей. SQL и атомарность — PostgreSQL-тесты.
/// </summary>
internal sealed class LaboratoryServiceHarness
{
    internal Mock<ILaboratoryRepository> Repository { get; } = new();
    internal Mock<ILaboratoryReportFileStorage> Storage { get; } = new();
    internal Mock<IGroupRepository> Groups { get; } = new();
    internal Mock<IPostRepository> Posts { get; } = new();
    internal Mock<INotificationRepository> NotificationStore { get; } = new();
    internal Mock<INotificationPushService> Push { get; } = new();

    /// <summary>Уведомления, записанные в историю (кому и что)</summary>
    internal List<NotificationModel> Notifications { get; } = [];

    /// <summary>Получатели push-сообщений SignalR</summary>
    internal List<(Guid UserId, NotificationMessageDto Message)> Pushes { get; } = [];

    internal LaboratoryServiceHarness()
    {
        NotificationStore.Setup(x => x.CreateAsync(It.IsAny<NotificationModel>(), It.IsAny<CancellationToken>()))
            .Callback((NotificationModel notification, CancellationToken _) => Notifications.Add(notification))
            .Returns(Task.CompletedTask);
        // Уведомления многим получателям сохраняются одной пачкой (EXTRA-PERF)
        NotificationStore.Setup(x => x.CreateManyAsync(It.IsAny<IReadOnlyCollection<NotificationModel>>(), It.IsAny<CancellationToken>()))
            .Callback((IReadOnlyCollection<NotificationModel> batch, CancellationToken _) => Notifications.AddRange(batch))
            .Returns(Task.CompletedTask);
        Push.Setup(x => x.SendToUserAsync(It.IsAny<Guid>(), It.IsAny<NotificationMessageDto>(), It.IsAny<CancellationToken>()))
            .Callback((Guid userId, NotificationMessageDto message, CancellationToken _) => Pushes.Add((userId, message)))
            .Returns(Task.CompletedTask);
    }

    /// <summary>Группы, которые репозиторий считает доступными пользователю (свои для преподавателя, все для админа)</summary>
    internal void TeacherGroups(params Guid[] ids) =>
        Groups.Setup(x => x.GetTeacherGroupsAsync(It.IsAny<Guid>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ids.Select(id => new GetGroupListItemDto { Id = id, Name = "Группа" }).ToArray());

    internal LaboratoryService Create(Guid userId, UserRole role) => Create(new CurrentUser(userId, role));

    /// <summary>Сервис с текущим пользователем из запроса — для хоста с настоящим JWT</summary>
    internal LaboratoryService Create(IJwtService currentUser) =>
        new(Repository.Object,
            Storage.Object,
            new LaboratoryFlagHashService(),
            currentUser,
            Push.Object,
            NotificationStore.Object,
            Posts.Object,
            Groups.Object,
            Mock.Of<ILaboratoryFlagVerifier>(),
            new FlagAttemptLimiter(Options.Create(new FlagAttemptOptions()), TimeProvider.System),
            new PersonalFlagService(Options.Create(new PersonalFlagOptions())));

    private sealed class CurrentUser(Guid userId, UserRole role) : IJwtService
    {
        public GeneratedAccessTokenDto GenerateAccessToken(TokenUserDataDto userData) => throw new NotSupportedException();

        public CurrentTokenUserDto GetCurrentUser() => new(userId, role);
    }
}
