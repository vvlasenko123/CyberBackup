using Application.Abstractions.Services.Auth;
using Application.Abstractions.Services.Mail;
using Xunit;

namespace Tests;

/// <summary>
/// Шаблоны писем учётной записи (CB-20): экранирование, срок с сервера, ширина до 560 px, текстовая версия
/// </summary>
public sealed class AccountEmailTemplateTests
{
    [Fact]
    public void Password_reset_email_matches_layout_contract()
    {
        var mail = AccountEmailTemplates.PasswordReset("https://neolab.example.ru/reset-password#token=abc", TimeSpan.FromMinutes(30));

        Assert.Equal("Восстановление пароля в NeoLab", mail.Subject);
        Assert.Contains("max-width:560px", mail.HtmlBody);
        Assert.Contains("<!--[if mso]><table role=\"presentation\" width=\"560\"", mail.HtmlBody);
        Assert.Contains("href=\"https://neolab.example.ru/reset-password#token=abc\"", mail.HtmlBody);
        Assert.Contains("Задать новый пароль", mail.HtmlBody);
        Assert.Contains("Ссылка действует 30 минут с момента запроса.", mail.HtmlBody);
        Assert.Contains("padding-left:20px", mail.HtmlBody);
        Assert.DoesNotContain("<script", mail.HtmlBody, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Задать новый пароль: https://neolab.example.ru/reset-password#token=abc", mail.TextBody);
        Assert.DoesNotContain("<", mail.TextBody);
    }

    [Fact]
    public void Substituted_values_are_html_encoded()
    {
        var mail = AccountEmailTemplates.EmailConfirmation("https://x.ru/confirm-email#token=\"><script>alert(1)</script>",
            TimeSpan.FromHours(48));

        Assert.DoesNotContain("<script>", mail.HtmlBody);
        Assert.DoesNotContain("token=\">", mail.HtmlBody);
        Assert.Contains("token=&quot;&gt;&lt;script&gt;", mail.HtmlBody);
        Assert.Contains("Подтвердить адрес", mail.HtmlBody);
        Assert.Contains("Ссылка действует 48 часов.", mail.TextBody);
    }

    [Theory]
    [InlineData(30, "30 минут")]
    [InlineData(1, "1 минуту")]
    [InlineData(22, "22 минуты")]
    [InlineData(60, "1 час")]
    [InlineData(180, "3 часа")]
    [InlineData(48 * 60, "48 часов")]
    [InlineData(72 * 60, "3 дня")]
    [InlineData(21 * 24 * 60, "21 день")]
    [InlineData(90, "90 минут")]
    public void Lifetime_is_written_in_russian(int minutes, string expected)
    {
        Assert.Equal(expected, RussianDuration.Format(TimeSpan.FromMinutes(minutes)));
    }

    [Theory]
    [InlineData("https://neolab.example.ru", true)]
    [InlineData("http://localhost:5173/", true)]
    [InlineData("neolab.example.ru", false)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("https://neolab.example.ru/?next=evil", false)]
    [InlineData("https://user@neolab.example.ru", false)]
    public void Public_app_url_is_validated(string url, bool valid)
    {
        var options = new AccountEmailOptions { PublicAppUrl = url };
        Assert.Equal(valid, options.Validate(null, options).Succeeded);
    }
}
