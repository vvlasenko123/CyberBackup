using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Api.Tests.Support;
using Application.Abstractions.Services.Mail;
using Moq;
using Xunit;

namespace Api.Tests;

public sealed class MailApiTests : IDisposable
{
    private readonly AuthTestHost _app = new();

    [Theory]
    [InlineData(null, HttpStatusCode.Unauthorized)]
    [InlineData("student", HttpStatusCode.Forbidden)]
    [InlineData("teacher", HttpStatusCode.Forbidden)]
    [InlineData("admin", HttpStatusCode.Forbidden)]
    [InlineData("superadmin", HttpStatusCode.OK)]
    public async Task Only_superadmin_can_send_a_test_email(string? role, HttpStatusCode expected)
    {
        _app.Mail.Setup(x => x.SendAsync("recipient@example.com", It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync("test-message@example.com");
        using var response = await Send(role, "recipient@example.com");
        Assert.Equal(expected, response.StatusCode);
        _app.Mail.Verify(x => x.SendAsync("recipient@example.com", "CyberBackup: проверка почты",
            It.Is<string>(text => text.Contains("Тестовое письмо")), It.IsAny<CancellationToken>()),
            role == "superadmin" ? Times.Once() : Times.Never());
        if (role == "superadmin") Assert.Contains("test-message@example.com", await response.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("")]
    [InlineData("broken")]
    public async Task Invalid_recipient_is_rejected_before_sending(string recipient)
    {
        Assert.Equal(HttpStatusCode.BadRequest, (await Send("superadmin", recipient)).StatusCode);
        _app.Mail.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(false, HttpStatusCode.ServiceUnavailable)]
    [InlineData(true, HttpStatusCode.BadGateway)]
    public async Task SMTP_errors_do_not_expose_credentials(bool enabled, HttpStatusCode expected)
    {
        Exception error = enabled ? new EmailDeliveryException(new Exception("secret-password")) : new EmailNotConfiguredException();
        _app.Mail.Setup(x => x.SendAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(error);
        using var response = await Send("superadmin", "recipient@example.com");
        Assert.Equal(expected, response.StatusCode);
        Assert.DoesNotContain("secret-password", await response.Content.ReadAsStringAsync());
    }
    private Task<HttpResponseMessage> Send(string? role, string recipient)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/public/api/v1/admin/mail/test") { Content = JsonContent.Create(new { to = recipient }) };
        if (role is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _app.Token(role));
        return _app.Client.SendAsync(request);
    }
    public void Dispose() => _app.Dispose();
}
