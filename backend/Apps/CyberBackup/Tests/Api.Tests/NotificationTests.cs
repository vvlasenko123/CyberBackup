using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Api.Tests.Support;
using Application.Abstractions.Services.Calendar.Contracts;
using Application.DTO.Calendar;
using Domain.Calendar;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Xunit;

namespace Api.Tests;

public sealed class NotificationTests : IDisposable
{
    private readonly AuthTestHost _app = new();
    private const string NotificationsPath = "/public/api/v1/notifications";

    [Theory]
    [InlineData("student")]
    [InlineData("teacher")]
    [InlineData("admin")]
    [InlineData("superadmin")]
    public async Task History_and_read_all_use_token_owner_even_if_another_user_is_requested(string role)
    {
        var otherUser = Guid.NewGuid();
        var notification = new NotificationModel(Guid.NewGuid(), _app.User.Id, null, "Report reviewed", "Accepted", false, DateTimeOffset.UtcNow);
        _app.Notifications.Setup(x => x.GetForUserAsync(_app.User.Id, 50, It.IsAny<CancellationToken>()))
            .ReturnsAsync([notification]);
        using var history = Request(HttpMethod.Get, NotificationsPath + "?userId=" + otherUser, role);
        using var response = await _app.Client.SendAsync(history);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var data = await response.Content.ReadFromJsonAsync<GetNotificationDto[]>();
        var item = Assert.Single(data!);
        Assert.Equal(notification.Id, item.Id);
        Assert.Equal(notification.Title, item.Title);
        Assert.Equal(notification.Message, item.Message);
        Assert.False(item.IsRead);
        using var markRead = Request(HttpMethod.Post, NotificationsPath + "/read-all?userId=" + otherUser, role);
        markRead.Content = JsonContent.Create(new { userId = otherUser });
        Assert.Equal(HttpStatusCode.OK, (await _app.Client.SendAsync(markRead)).StatusCode);
        _app.Notifications.Verify(x => x.GetForUserAsync(_app.User.Id, 50, It.IsAny<CancellationToken>()), Times.Once);
        _app.Notifications.Verify(x => x.MarkAllReadAsync(_app.User.Id, It.IsAny<CancellationToken>()), Times.Once);
        _app.Notifications.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData("GET", "", null, HttpStatusCode.Unauthorized)]
    [InlineData("POST", "/read-all", null, HttpStatusCode.Unauthorized)]
    [InlineData("GET", "", "unknown", HttpStatusCode.Forbidden)]
    [InlineData("POST", "/read-all", "unknown", HttpStatusCode.Forbidden)]
    public async Task History_and_mark_read_require_a_supported_role(string method, string suffix, string? role, HttpStatusCode expected)
    {
        using var request = Request(new HttpMethod(method), NotificationsPath + suffix, role);
        Assert.Equal(expected, (await _app.Client.SendAsync(request)).StatusCode);
        _app.Notifications.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData("missing", HttpStatusCode.Unauthorized)]
    [InlineData("expired", HttpStatusCode.Unauthorized)]
    [InlineData("valid", HttpStatusCode.OK)]
    public async Task Hub_accepts_query_token_only_when_valid(string kind, HttpStatusCode expected)
    {
        var query = kind == "missing" ? "" : "&access_token=" + Uri.EscapeDataString(_app.Token(kind: kind));
        using var response = await _app.Client.PostAsync("/notification-hub/negotiate?negotiateVersion=1" + query, null);
        Assert.Equal(expected, response.StatusCode);
    }

    [Fact]
    public async Task Query_token_cannot_authorize_regular_HTTP_endpoints()
    {
        using var response = await _app.Client.GetAsync(NotificationsPath + "?access_token=" + Uri.EscapeDataString(_app.Token()));
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task SignalR_delivers_each_notification_only_to_its_recipient_using_sub_claim()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var otherUser = Guid.NewGuid();
        using var first = await Connect(_app.User.Id, timeout.Token);
        using var second = await Connect(otherUser, timeout.Token);
        using var scope = _app.Host.Services.CreateScope();
        var push = scope.ServiceProvider.GetRequiredService<INotificationPushService>();
        var firstMessage = new NotificationMessageDto(Guid.NewGuid(), "First", "Private to first user", DateTimeOffset.UtcNow);
        var secondMessage = new NotificationMessageDto(Guid.NewGuid(), "Second", "Private to second user", DateTimeOffset.UtcNow);
        await push.SendToUserAsync(_app.User.Id, firstMessage, timeout.Token);
        await push.SendToUserAsync(otherUser, secondMessage, timeout.Token);
        var firstFrame = await Receive(first, timeout.Token);
        var secondFrame = await Receive(second, timeout.Token);
        Assert.Equal("NotificationReceived", firstFrame.GetProperty("target").GetString());
        Assert.Equal("NotificationReceived", secondFrame.GetProperty("target").GetString());
        Assert.Equal(firstMessage.Id, firstFrame.GetProperty("arguments")[0].GetProperty("id").GetGuid());
        Assert.Equal(secondMessage.Id, secondFrame.GetProperty("arguments")[0].GetProperty("id").GetGuid());
        Assert.Equal(firstMessage.Message, firstFrame.GetProperty("arguments")[0].GetProperty("message").GetString());
    }

    private async Task<WebSocket> Connect(Guid user, CancellationToken ct)
    {
        var client = _app.Host.GetTestServer().CreateWebSocketClient();
        var socket = await client.ConnectAsync(new Uri("ws://localhost/notification-hub?access_token=" + Uri.EscapeDataString(_app.Token(userId: user))), ct);
        await Send(socket, "{\"protocol\":\"json\",\"version\":1}", ct);
        Assert.Equal(JsonValueKind.Object, (await Receive(socket, ct)).ValueKind);
        // A completion proves that the server finished registering this connection before publishing.
        await Send(socket, "{\"type\":1,\"invocationId\":\"ready\",\"target\":\"__test_ready__\",\"arguments\":[]}", ct);
        Assert.Equal("ready", (await Receive(socket, ct)).GetProperty("invocationId").GetString());
        return socket;
    }
    private static Task Send(WebSocket socket, string json, CancellationToken ct) =>
        socket.SendAsync(new ArraySegment<byte>(Encoding.UTF8.GetBytes(json + '\u001e')), WebSocketMessageType.Text, true, ct);
    private static async Task<JsonElement> Receive(WebSocket socket, CancellationToken ct)
    {
        var bytes = new byte[8192];
        using var buffer = new MemoryStream();
        WebSocketReceiveResult frame;
        do {
            frame = await socket.ReceiveAsync(new ArraySegment<byte>(bytes), ct);
            Assert.NotEqual(WebSocketMessageType.Close, frame.MessageType);
            buffer.Write(bytes, 0, frame.Count);
        } while (!frame.EndOfMessage);
        var text = Encoding.UTF8.GetString(buffer.ToArray()).TrimEnd('\u001e');
        return JsonDocument.Parse(text).RootElement.Clone();
    }
    private HttpRequestMessage Request(HttpMethod method, string path, string? role)
    {
        var request = new HttpRequestMessage(method, path);
        if (role is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _app.Token(role));
        return request;
    }
    public void Dispose() => _app.Dispose();
}
