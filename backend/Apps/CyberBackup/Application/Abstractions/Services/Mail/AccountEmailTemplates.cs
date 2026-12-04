using System.Text;
using System.Text.Encodings.Web;
using System.Text.Unicode;

namespace Application.Abstractions.Services.Mail;

/// <summary>
/// Готовое письмо: тема, HTML и текстовая версия
/// </summary>
public sealed record RenderedEmail(string Subject, string HtmlBody, string TextBody);

/// <summary>
/// Шаблоны писем учётной записи по макету CB-20 (стр. 28, 30): светлая карточка до 560 px, вёрстка таблицами
/// с inline-стилями (Gmail, Outlook, Apple Mail, Яндекс), кнопка-ссылка, срок действия ссылки с сервера.
/// Все подставляемые значения экранируются
/// </summary>
public static class AccountEmailTemplates
{
    public const string PasswordResetKind = "password_reset";
    public const string EmailConfirmationKind = "email_confirmation";

    /// <summary>Экранирует служебные символы HTML, но оставляет кириллицу читаемой (HtmlEncoder.Default кодирует её в &amp;#x…;)</summary>
    private static readonly HtmlEncoder Encoder = HtmlEncoder.Create(UnicodeRanges.All);

    private const string Font = "-apple-system,BlinkMacSystemFont,'Segoe UI',Roboto,Helvetica,Arial,sans-serif";

    /// <summary>
    /// Письмо со ссылкой сброса пароля
    /// </summary>
    public static RenderedEmail PasswordReset(string resetUrl, TimeSpan lifetime)
    {
        var validity = $"Ссылка действует {RussianDuration.Format(lifetime)} с момента запроса.";
        return Render(
            subject: "Восстановление пароля в NeoLab",
            preheader: "Перейдите по ссылке, чтобы задать новый пароль.",
            title: "Восстановление пароля",
            lead: "Вы запросили смену пароля для аккаунта NeoLab. Нажмите кнопку, чтобы задать новый пароль.",
            buttonText: "Задать новый пароль",
            url: resetUrl,
            validity: validity,
            footer: ["Если Вы не запрашивали смену пароля, ничего делать не нужно.", "Ваш пароль останется прежним."]);
    }

    /// <summary>
    /// Письмо со ссылкой подтверждения адреса
    /// </summary>
    public static RenderedEmail EmailConfirmation(string confirmUrl, TimeSpan lifetime)
    {
        var validity = $"Ссылка действует {RussianDuration.Format(lifetime)}.";
        return Render(
            subject: "Подтвердите адрес в NeoLab",
            preheader: "Подтвердите, что этот адрес принадлежит Вам.",
            title: "Подтверждение адреса",
            lead: "Для этого адреса создан аккаунт NeoLab. Нажмите кнопку, чтобы подтвердить, что адрес принадлежит Вам.",
            buttonText: "Подтвердить адрес",
            url: confirmUrl,
            validity: validity,
            footer: ["Если Вы не регистрировались в NeoLab, просто проигнорируйте это письмо."]);
    }

    private static RenderedEmail Render(
        string subject,
        string preheader,
        string title,
        string lead,
        string buttonText,
        string url,
        string validity,
        IReadOnlyList<string> footer)
    {
        var e = Encoder;
        var href = e.Encode(url);
        var footerHtml = string.Join("<br>", footer.Select(e.Encode));

        var html = $$"""
            <!DOCTYPE html>
            <html lang="ru" xmlns="http://www.w3.org/1999/xhtml">
            <head>
            <meta charset="utf-8">
            <meta name="viewport" content="width=device-width,initial-scale=1">
            <meta name="x-apple-disable-message-reformatting">
            <meta name="color-scheme" content="light">
            <meta name="supported-color-schemes" content="light">
            <title>{{e.Encode(subject)}}</title>
            <style>
            @media only screen and (max-width:600px){
            .nl-outer{padding:20px 0 !important}
            .nl-card{border-radius:0 !important}
            .nl-pad{padding-left:20px !important;padding-right:20px !important}
            .nl-btn a{display:block !important}
            }
            </style>
            </head>
            <body style="margin:0;padding:0;background-color:#EEF2F5;-webkit-text-size-adjust:100%;">
            <div style="display:none;max-height:0;overflow:hidden;mso-hide:all;font-size:1px;line-height:1px;color:#EEF2F5;">{{e.Encode(preheader)}}</div>
            <table role="presentation" width="100%" cellpadding="0" cellspacing="0" border="0" bgcolor="#EEF2F5" style="background-color:#EEF2F5;">
            <tr><td align="center" class="nl-outer" style="padding:40px 12px;">
            <!--[if mso]><table role="presentation" width="560" cellpadding="0" cellspacing="0" border="0"><tr><td><![endif]-->
            <table role="presentation" class="nl-card" width="100%" cellpadding="0" cellspacing="0" border="0" bgcolor="#FFFFFF" style="max-width:560px;background-color:#FFFFFF;border-radius:16px;">
            <tr><td class="nl-pad" style="padding:28px 32px 0 32px;font-family:{{Font}};font-size:22px;line-height:28px;font-weight:700;color:#111827;">Neo<span style="color:#1E6BB8;">Lab</span></td></tr>
            <tr><td class="nl-pad" style="padding:20px 32px 0 32px;"><table role="presentation" width="100%" cellpadding="0" cellspacing="0" border="0"><tr><td style="border-top:1px solid #E5E7EB;font-size:0;line-height:0;height:1px;">&nbsp;</td></tr></table></td></tr>
            <tr><td class="nl-pad" style="padding:24px 32px 0 32px;font-family:{{Font}};font-size:26px;line-height:32px;font-weight:700;color:#111827;">{{e.Encode(title)}}</td></tr>
            <tr><td class="nl-pad" style="padding:12px 32px 0 32px;font-family:{{Font}};font-size:16px;line-height:24px;color:#374151;">{{e.Encode(lead)}}</td></tr>
            <tr><td class="nl-pad nl-btn" style="padding:24px 32px 0 32px;">
            <table role="presentation" cellpadding="0" cellspacing="0" border="0"><tr>
            <td align="center" bgcolor="#1E6BB8" style="border-radius:8px;background-color:#1E6BB8;">
            <a href="{{href}}" target="_blank" rel="noopener noreferrer" style="display:inline-block;padding:14px 32px;font-family:{{Font}};font-size:15px;line-height:20px;font-weight:600;color:#FFFFFF;text-decoration:none;border-radius:8px;">{{e.Encode(buttonText)}}</a>
            </td></tr></table>
            </td></tr>
            <tr><td class="nl-pad" style="padding:16px 32px 0 32px;font-family:{{Font}};font-size:14px;line-height:20px;color:#6B7280;">{{e.Encode(validity)}}</td></tr>
            <tr><td class="nl-pad" style="padding:12px 32px 0 32px;font-family:{{Font}};font-size:13px;line-height:20px;color:#6B7280;">Если кнопка не открывается, скопируйте ссылку в браузер:<br><a href="{{href}}" target="_blank" rel="noopener noreferrer" style="color:#1E6BB8;text-decoration:underline;word-break:break-all;">{{href}}</a></td></tr>
            <tr><td class="nl-pad" style="padding:24px 32px 0 32px;"><table role="presentation" width="100%" cellpadding="0" cellspacing="0" border="0"><tr><td style="border-top:1px solid #E5E7EB;font-size:0;line-height:0;height:1px;">&nbsp;</td></tr></table></td></tr>
            <tr><td class="nl-pad" style="padding:20px 32px 28px 32px;font-family:{{Font}};font-size:14px;line-height:22px;color:#4B5563;">{{footerHtml}}</td></tr>
            </table>
            <!--[if mso]></td></tr></table><![endif]-->
            </td></tr>
            </table>
            </body>
            </html>
            """;

        var text = new StringBuilder()
            .AppendLine(title)
            .AppendLine()
            .AppendLine(lead)
            .AppendLine()
            .AppendLine($"{buttonText}: {url}")
            .AppendLine()
            .AppendLine(validity)
            .AppendLine()
            .AppendLine(string.Join(Environment.NewLine, footer))
            .AppendLine()
            .Append("— NeoLab")
            .ToString();

        return new RenderedEmail(subject, html, text);
    }
}

/// <summary>
/// Срок по-русски: «30 минут», «1 час», «48 часов», «3 дня»
/// </summary>
public static class RussianDuration
{
    public static string Format(TimeSpan duration)
    {
        var totalMinutes = (long)Math.Round(duration.TotalMinutes);

        // До 48 часов включительно срок понятнее в часах, дальше — в целых днях
        if (totalMinutes > 48 * 60 && totalMinutes % (24 * 60) == 0)
        {
            var days = totalMinutes / (24 * 60);
            return $"{days} {Plural(days, "день", "дня", "дней")}";
        }

        if (totalMinutes % 60 == 0 && totalMinutes >= 60)
        {
            var hours = totalMinutes / 60;
            return $"{hours} {Plural(hours, "час", "часа", "часов")}";
        }

        return $"{totalMinutes} {Plural(totalMinutes, "минуту", "минуты", "минут")}";
    }

    private static string Plural(long n, string one, string few, string many)
    {
        var mod100 = n % 100;
        var mod10 = n % 10;
        if (mod100 is >= 11 and <= 14) return many;
        return mod10 switch
        {
            1 => one,
            >= 2 and <= 4 => few,
            _ => many
        };
    }
}
