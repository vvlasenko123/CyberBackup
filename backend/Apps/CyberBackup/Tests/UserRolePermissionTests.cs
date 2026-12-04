using Application.Abstractions.Services.Auth.Contracts;
using Application.Abstractions.Services.User.Contracts;
using Application.Abstractions.UseCases.User;
using Application.DTO.Auth;
using Application.DTO.User;
using Application.DTO.User.Validate;
using Domain.User;
using Domain.User.Enums;
using Domain.User.ValueObjects;
using Infrastructure.Exceptions;

namespace Tests;

/// <summary>
/// Права ролей при управлении пользователями (CB-7, ТиППИ: авторизация и права ролей).
/// Правило: суперадминистратор управляет всеми, кроме суперадминистраторов; администратор — только студентами
/// и преподавателями и не может повысить их до администратора; преподаватель и студент пользователями не управляют.
/// </summary>
public sealed class UserRolePermissionTests
{
    private static readonly UserRole[] AllRoles = Enum.GetValues<UserRole>();

    [Theory]
    [InlineData(UserRole.SuperAdmin, UserRole.Admin)]
    [InlineData(UserRole.SuperAdmin, UserRole.Teacher)]
    [InlineData(UserRole.SuperAdmin, UserRole.Student)]
    [InlineData(UserRole.Admin, UserRole.Teacher)]
    [InlineData(UserRole.Admin, UserRole.Student)]
    public void Create_is_allowed(UserRole current, UserRole created) =>
        UserRolePermissionValidator.ValidateCreate(current, created);

    [Theory]
    [InlineData(UserRole.SuperAdmin, UserRole.SuperAdmin)]
    [InlineData(UserRole.Admin, UserRole.Admin)]
    [InlineData(UserRole.Admin, UserRole.SuperAdmin)]
    [InlineData(UserRole.Teacher, UserRole.Student)]
    [InlineData(UserRole.Teacher, UserRole.Teacher)]
    [InlineData(UserRole.Student, UserRole.Student)]
    public void Create_is_forbidden(UserRole current, UserRole created) =>
        AssertForbidden(() => UserRolePermissionValidator.ValidateCreate(current, created));

    [Theory]
    [InlineData(UserRole.SuperAdmin, UserRole.Student, UserRole.Admin)]
    [InlineData(UserRole.SuperAdmin, UserRole.Admin, UserRole.Teacher)]
    [InlineData(UserRole.Admin, UserRole.Student, UserRole.Teacher)]
    [InlineData(UserRole.Admin, UserRole.Teacher, UserRole.Teacher)]
    public void Update_is_allowed(UserRole current, UserRole before, UserRole after) =>
        UserRolePermissionValidator.ValidateUpdate(current, before, after);

    [Theory]
    [InlineData(UserRole.SuperAdmin, UserRole.SuperAdmin, UserRole.SuperAdmin)]
    [InlineData(UserRole.SuperAdmin, UserRole.Admin, UserRole.SuperAdmin)]
    [InlineData(UserRole.Admin, UserRole.Student, UserRole.Admin)]
    [InlineData(UserRole.Admin, UserRole.Admin, UserRole.Student)]
    [InlineData(UserRole.Admin, UserRole.Admin, UserRole.Admin)]
    [InlineData(UserRole.Teacher, UserRole.Student, UserRole.Student)]
    [InlineData(UserRole.Student, UserRole.Student, UserRole.Student)]
    public void Update_is_forbidden(UserRole current, UserRole before, UserRole after) =>
        AssertForbidden(() => UserRolePermissionValidator.ValidateUpdate(current, before, after));

    [Theory]
    [InlineData(UserRole.SuperAdmin, UserRole.Admin)]
    [InlineData(UserRole.SuperAdmin, UserRole.Student)]
    [InlineData(UserRole.Admin, UserRole.Teacher)]
    [InlineData(UserRole.Admin, UserRole.Student)]
    public void Delete_is_allowed(UserRole current, UserRole deleted) =>
        UserRolePermissionValidator.ValidateDelete(current, deleted);

    [Theory]
    [InlineData(UserRole.SuperAdmin, UserRole.SuperAdmin)]
    [InlineData(UserRole.Admin, UserRole.Admin)]
    [InlineData(UserRole.Admin, UserRole.SuperAdmin)]
    [InlineData(UserRole.Teacher, UserRole.Student)]
    [InlineData(UserRole.Student, UserRole.Teacher)]
    public void Delete_is_forbidden(UserRole current, UserRole deleted) =>
        AssertForbidden(() => UserRolePermissionValidator.ValidateDelete(current, deleted));

    [Fact]
    public void Nobody_creates_changes_or_deletes_a_superadmin_through_the_api()
    {
        foreach (var current in AllRoles)
        {
            AssertForbidden(() => UserRolePermissionValidator.ValidateCreate(current, UserRole.SuperAdmin));
            AssertForbidden(() => UserRolePermissionValidator.ValidateDelete(current, UserRole.SuperAdmin));

            foreach (var other in AllRoles)
            {
                AssertForbidden(() => UserRolePermissionValidator.ValidateUpdate(current, UserRole.SuperAdmin, other));
                AssertForbidden(() => UserRolePermissionValidator.ValidateUpdate(current, other, UserRole.SuperAdmin));
            }
        }
    }

    [Fact]
    public void Teachers_and_students_cannot_manage_any_user()
    {
        foreach (var current in new[] { UserRole.Teacher, UserRole.Student })
        {
            foreach (var target in AllRoles)
            {
                AssertForbidden(() => UserRolePermissionValidator.ValidateCreate(current, target));
                AssertForbidden(() => UserRolePermissionValidator.ValidateDelete(current, target));

                foreach (var after in AllRoles)
                {
                    AssertForbidden(() => UserRolePermissionValidator.ValidateUpdate(current, target, after));
                }
            }
        }
    }

    [Fact]
    public async Task Create_use_case_checks_the_role_before_creating_and_records_the_author()
    {
        var admin = Guid.NewGuid();
        var service = new RecordingCreateService();
        var useCase = new CreateUserUseCaseManager(service, new FixedJwt(admin, UserRole.Admin));

        var forbidden = await Assert.ThrowsAsync<BusinessException>(() =>
            useCase.Execute(new UserDto { Role = UserRole.Admin }, CancellationToken.None));
        Assert.Equal(ErrorCodes.UserRoleForbidden, forbidden.Code);
        await useCase.Execute(new UserDto { Role = UserRole.Teacher }, CancellationToken.None);

        var created = Assert.Single(service.Created);
        Assert.Equal(UserRole.Teacher, created.Request.Role);
        Assert.Equal(admin, created.AuthorId);
    }

    [Fact]
    public async Task Update_use_case_rejects_unknown_users_and_forbidden_role_changes_without_saving()
    {
        var student = Guid.NewGuid();
        var otherAdmin = Guid.NewGuid();
        var service = new RecordingUserService(User(student, UserRole.Student), User(otherAdmin, UserRole.Admin));
        var useCase = new UpdateUserUseCaseManager(service, new FixedJwt(Guid.NewGuid(), UserRole.Admin));

        var missing = await Assert.ThrowsAsync<BusinessException>(() =>
            useCase.Execute(new UpdateUserDto { Id = Guid.NewGuid(), Role = UserRole.Student }, CancellationToken.None));
        var promote = await Assert.ThrowsAsync<BusinessException>(() =>
            useCase.Execute(new UpdateUserDto { Id = student, Role = UserRole.Admin }, CancellationToken.None));
        var peer = await Assert.ThrowsAsync<BusinessException>(() =>
            useCase.Execute(new UpdateUserDto { Id = otherAdmin, Role = UserRole.Admin }, CancellationToken.None));

        Assert.Equal(ErrorCodes.UserNotFound, missing.Code);
        Assert.Equal(ErrorCodes.UserRoleForbidden, promote.Code);
        Assert.Equal(ErrorCodes.UserRoleForbidden, peer.Code);
        Assert.Empty(service.Updated);

        await useCase.Execute(new UpdateUserDto { Id = student, Role = UserRole.Teacher }, CancellationToken.None);

        Assert.Equal(student, Assert.Single(service.Updated).Id);
    }

    [Fact]
    public async Task Delete_use_case_forbids_self_deletion_unknown_users_and_peers()
    {
        var admin = Guid.NewGuid();
        var otherAdmin = Guid.NewGuid();
        var teacher = Guid.NewGuid();
        var service = new RecordingUserService(User(admin, UserRole.Admin), User(otherAdmin, UserRole.Admin), User(teacher, UserRole.Teacher));
        var useCase = new DeleteUserUseCaseManager(service, new FixedJwt(admin, UserRole.Admin));

        var self = await Assert.ThrowsAsync<BusinessException>(() => useCase.Execute(admin, CancellationToken.None));
        var missing = await Assert.ThrowsAsync<BusinessException>(() => useCase.Execute(Guid.NewGuid(), CancellationToken.None));
        var peer = await Assert.ThrowsAsync<BusinessException>(() => useCase.Execute(otherAdmin, CancellationToken.None));

        Assert.Equal(ErrorCodes.UserSelfDeleteForbidden, self.Code);
        Assert.Equal(ErrorCodes.UserNotFound, missing.Code);
        Assert.Equal(ErrorCodes.UserRoleForbidden, peer.Code);
        Assert.Empty(service.Deleted);

        await useCase.Execute(teacher, CancellationToken.None);

        Assert.Equal(teacher, Assert.Single(service.Deleted));
    }

    private static void AssertForbidden(Action action)
    {
        var error = Assert.Throws<BusinessException>(action);
        Assert.Equal(ErrorCodes.UserRoleForbidden, error.Code);
    }

    private static UserModel User(Guid id, UserRole role) =>
        new(id, new Email($"{id:N}@example.com"), new FullName("Тестовый Пользователь"), new PasswordHash("hash"), role,
            true, false, null, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, null, null, null, null, null);

    private sealed class FixedJwt(Guid userId, UserRole role) : IJwtService
    {
        public GeneratedAccessTokenDto GenerateAccessToken(TokenUserDataDto userData) => throw new NotSupportedException();

        public CurrentTokenUserDto GetCurrentUser() => new(userId, role);
    }

    private sealed class RecordingCreateService : ICreateUserService
    {
        public List<(UserDto Request, Guid AuthorId)> Created { get; } = [];

        public Task<Guid> Create(UserDto request, Guid currentUserId, CancellationToken token)
        {
            Created.Add((request, currentUserId));
            return Task.FromResult(Guid.NewGuid());
        }
    }

    private sealed class RecordingUserService(params UserModel[] users) : IUpdateUserService, IDeleteUserService
    {
        public List<UpdateUserDto> Updated { get; } = [];

        public List<Guid> Deleted { get; } = [];

        public Task<UserModel?> GetForUpdate(Guid id, CancellationToken cancellationToken) => Find(id);

        public Task<UserModel?> GetForDelete(Guid id, CancellationToken cancellationToken) => Find(id);

        public Task Update(UpdateUserDto request, CancellationToken cancellationToken)
        {
            Updated.Add(request);
            return Task.CompletedTask;
        }

        public Task Delete(Guid request, CancellationToken cancellationToken)
        {
            Deleted.Add(request);
            return Task.CompletedTask;
        }

        private Task<UserModel?> Find(Guid id) => Task.FromResult(users.FirstOrDefault(user => user.Id == id));
    }
}
