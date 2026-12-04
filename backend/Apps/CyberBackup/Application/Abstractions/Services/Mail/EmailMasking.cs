namespace Application.Abstractions.Services.Mail;

/// <summary>
/// Маскирование адреса для журналов: student@urfu.ru → s***@u***.ru
/// </summary>
public static class EmailMasking
{
    public static string Mask(string? email)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            return "***";
        }

        var at = email.LastIndexOf('@');
        if (at <= 0 || at == email.Length - 1)
        {
            return "***";
        }

        var domain = email[(at + 1)..];
        var dot = domain.LastIndexOf('.');
        var tld = dot > 0 ? domain[dot..] : string.Empty;

        return $"{email[0]}***@{domain[0]}***{tld}";
    }
}
