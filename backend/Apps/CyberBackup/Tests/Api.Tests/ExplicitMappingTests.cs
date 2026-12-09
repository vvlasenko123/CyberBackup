using System.Text.Json;
using Api.Controllers.Models.Request;
using Api.Mappings;
using Domain.Calendar;
using Domain.Calendar.Enums;
using Domain.User;
using Domain.User.Enums;
using Domain.User.ValueObjects;
using Xunit;

namespace Api.Tests;

/// <summary>
/// Форма ответов и DTO после явных мапперов <c>Api/Mappings</c>: имена полей в camelCase, порядок полей,
/// null, перечисления числом и даты со смещением — так, как их отдаёт MVC с настройками по умолчанию
/// </summary>
public sealed class ExplicitMappingTests
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    internal static readonly Guid UserId = Guid.Parse("0b9f2c1e-6a4d-4f3e-9c8a-1d2e3f405162");
    internal static readonly Guid AuthorId = Guid.Parse("7c1d2e3f-4a5b-4c6d-8e9f-a0b1c2d3e4f5");
    internal static readonly Guid EventId = Guid.Parse("11111111-2222-4333-8444-555555555555");

    internal static UserModel FullUser()
    {
        Assert.True(PhoneNumber.TryParse("+7 (912) 000-11-22", out var phone));
        return new UserModel(UserId, new Email("ivan.ivanov@example.com"), new FullName("Ivanov Ivan"),
            new PasswordHash("hash-must-not-leak"), UserRole.Teacher, isActive: true, mustChangePassword: true,
            createdBy: AuthorId,
            createdAt: new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero),
            updatedAt: new DateTimeOffset(2026, 12, 9, 10, 15, 30, TimeSpan.FromHours(5)),
            avatarPath: "avatars/secret-path.png",
            avatarUpdatedAt: new DateTimeOffset(2026, 12, 5, 8, 30, 0, TimeSpan.Zero),
            phone, telegram: "ivanov", vk: "id42", about: "About me");
    }

    internal static UserModel BareUser() => new(UserId, new Email("student@example.com"), new FullName("Petrova Anna"),
        new PasswordHash("hash"), UserRole.SuperAdmin, isActive: false, mustChangePassword: false, createdBy: null,
        createdAt: new DateTimeOffset(2026, 11, 30, 0, 0, 0, TimeSpan.Zero),
        updatedAt: new DateTimeOffset(2026, 11, 30, 0, 0, 0, TimeSpan.Zero),
        avatarPath: null, avatarUpdatedAt: null, phone: null, telegram: null, vk: null);

    internal static CalendarEventModel FullEvent() => new(EventId, UserId, "Lab defence", CalendarEventType.Webinar,
        CalendarEventStatus.Completed,
        new DateTimeOffset(2026, 12, 10, 9, 0, 0, TimeSpan.Zero),
        new DateTimeOffset(2026, 12, 10, 10, 30, 0, TimeSpan.Zero),
        new DateTimeOffset(2026, 12, 10, 8, 45, 0, TimeSpan.Zero),
        new DateTimeOffset(2026, 12, 10, 8, 45, 1, TimeSpan.Zero),
        new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero),
        new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.FromHours(5)));

    internal static CalendarEventModel BareEvent() => new(EventId, UserId, "Lecture", CalendarEventType.Lecture,
        CalendarEventStatus.Active,
        new DateTimeOffset(2026, 12, 11, 9, 0, 0, TimeSpan.Zero),
        new DateTimeOffset(2026, 12, 11, 10, 0, 0, TimeSpan.Zero),
        notifyAtUtc: null, notifiedAtUtc: null,
        new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero),
        new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero));

    [Fact]
    public void User_response_keeps_every_field_value_objects_as_strings_and_hides_password_and_avatar_path()
    {
        var json = JsonSerializer.Serialize(FullUser().ToResponse(), Web);

        Assert.Equal(
            "{\"id\":\"0b9f2c1e-6a4d-4f3e-9c8a-1d2e3f405162\",\"email\":\"ivan.ivanov@example.com\"," +
            "\"fullName\":\"Ivanov Ivan\",\"role\":1,\"isActive\":true,\"mustChangePassword\":true," +
            "\"createdBy\":\"7c1d2e3f-4a5b-4c6d-8e9f-a0b1c2d3e4f5\",\"createdAt\":\"2026-12-01T09:00:00+00:00\"," +
            "\"updatedAt\":\"2026-12-09T10:15:30+05:00\",\"avatarUpdatedAt\":\"2026-12-05T08:30:00+00:00\"," +
            // «+» экранируется кодировщиком по умолчанию — так же, как в ответе MVC
            "\"phone\":\"\\u002B79120001122\",\"telegram\":\"ivanov\",\"vk\":\"id42\",\"about\":\"About me\"}",
            json);
    }

    [Fact]
    public void User_response_writes_missing_optional_fields_as_null()
    {
        var json = JsonSerializer.Serialize(BareUser().ToResponse(), Web);

        Assert.Equal(
            "{\"id\":\"0b9f2c1e-6a4d-4f3e-9c8a-1d2e3f405162\",\"email\":\"student@example.com\"," +
            "\"fullName\":\"Petrova Anna\",\"role\":3,\"isActive\":false,\"mustChangePassword\":false," +
            "\"createdBy\":null,\"createdAt\":\"2026-11-30T00:00:00+00:00\",\"updatedAt\":\"2026-11-30T00:00:00+00:00\"," +
            "\"avatarUpdatedAt\":null,\"phone\":null,\"telegram\":null,\"vk\":null,\"about\":null}",
            json);
    }

    [Fact]
    public void User_list_keeps_order_and_empty_list_stays_an_empty_array()
    {
        var responses = new[] { BareUser(), FullUser() }.ToResponses();

        Assert.Equal(["student@example.com", "ivan.ivanov@example.com"], responses.Select(r => r.Email));
        Assert.Equal("[]", JsonSerializer.Serialize(Array.Empty<UserModel>().ToResponses(), Web));
    }

    [Fact]
    public void Calendar_event_response_keeps_enums_as_numbers_and_dates_with_offset()
    {
        var json = JsonSerializer.Serialize(FullEvent().ToResponse(), Web);

        Assert.Equal(
            "{\"id\":\"11111111-2222-4333-8444-555555555555\",\"userId\":\"0b9f2c1e-6a4d-4f3e-9c8a-1d2e3f405162\"," +
            "\"title\":\"Lab defence\",\"eventType\":1,\"status\":1," +
            "\"startsAtUtc\":\"2026-12-10T09:00:00+00:00\",\"endsAtUtc\":\"2026-12-10T10:30:00+00:00\"," +
            "\"notifyAtUtc\":\"2026-12-10T08:45:00+00:00\",\"notifiedAtUtc\":\"2026-12-10T08:45:01+00:00\"," +
            "\"createdAtUtc\":\"2026-12-01T12:00:00+00:00\",\"updatedAtUtc\":\"2026-12-02T12:00:00+05:00\"}",
            json);
    }

    [Fact]
    public void Calendar_event_without_notification_writes_nulls()
    {
        var response = new[] { BareEvent() }.ToResponses().Single();

        Assert.Equal(CalendarEventType.Lecture, response.EventType);
        Assert.Equal(CalendarEventStatus.Active, response.Status);
        Assert.Null(response.NotifyAtUtc);
        Assert.Null(response.NotifiedAtUtc);
        Assert.Contains("\"notifyAtUtc\":null,\"notifiedAtUtc\":null", JsonSerializer.Serialize(response, Web));
    }

    [Fact]
    public void Update_user_request_takes_id_from_route_and_keeps_null_password()
    {
        var id = Guid.NewGuid();
        var request = new UpdateUserRequest
        {
            Email = "a@example.com", FullName = "Name", Password = null, Role = UserRole.Admin,
            IsActive = true, MustChangePassword = true
        };

        var dto = request.ToDto(id);

        Assert.Equal(id, dto.Id);
        Assert.Equal("a@example.com", dto.Email);
        Assert.Equal("Name", dto.FullName);
        Assert.Null(dto.Password);
        Assert.Equal(UserRole.Admin, dto.Role);
        Assert.True(dto.IsActive);
        Assert.True(dto.MustChangePassword);
    }

    [Fact]
    public void Requests_copy_every_field_into_dto()
    {
        var register = new RegisterRequest { Email = "r@example.com", FullName = "Reg Name", Password = "p1" }.ToDto();
        Assert.Equal(("r@example.com", "Reg Name", "p1"), (register.Email, register.FullName, register.Password));

        var login = new LoginRequest { Email = "l@example.com", Password = "p2" }.ToDto();
        Assert.Equal(("l@example.com", "p2"), (login.Email, login.Password));

        var create = new CreateUserRequest
        {
            Email = "c@example.com", FullName = "Create Name", Password = "p3", Role = UserRole.Teacher
        }.ToDto();
        Assert.Equal(("c@example.com", "Create Name", "p3", UserRole.Teacher),
            (create.Email, create.FullName, create.Password, create.Role));

        var password = new ChangePasswordRequest { CurrentPassword = "old", NewPassword = "new" }.ToDto();
        Assert.Equal(("old", "new"), (password.CurrentPassword, password.NewPassword));

        var calendarEvent = new CreateCalendarEventRequest
        {
            Title = "Webinar", EventType = CalendarEventType.Webinar,
            StartsAtUtc = new DateTimeOffset(2026, 12, 12, 9, 0, 0, TimeSpan.FromHours(5)),
            EndsAtUtc = new DateTimeOffset(2026, 12, 12, 10, 0, 0, TimeSpan.FromHours(5)),
            NotifyAtUtc = null
        }.ToDto();
        Assert.Equal("Webinar", calendarEvent.Title);
        Assert.Equal(CalendarEventType.Webinar, calendarEvent.EventType);
        Assert.Equal(TimeSpan.FromHours(5), calendarEvent.StartsAtUtc.Offset);
        Assert.Equal(new DateTimeOffset(2026, 12, 12, 10, 0, 0, TimeSpan.FromHours(5)), calendarEvent.EndsAtUtc);
        Assert.Null(calendarEvent.NotifyAtUtc);
    }
}
