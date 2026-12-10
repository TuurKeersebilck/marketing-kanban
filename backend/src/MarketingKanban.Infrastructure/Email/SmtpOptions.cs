using MailKit.Security;
using Microsoft.Extensions.Configuration;

namespace MarketingKanban.Infrastructure.Email;

/// <summary>
/// SMTP settings from env vars (works with Mailjet and any SMTP server). Without SMTP_HOST email
/// is "not configured": mail stays queued until it is.
/// </summary>
public sealed record SmtpOptions(string? Host, int Port, string? User, string? Password, string? From, string FromName,
    SecureSocketOptions Security)
{
    public bool IsConfigured => !string.IsNullOrWhiteSpace(Host) && !string.IsNullOrWhiteSpace(From);

    public static SmtpOptions FromConfiguration(IConfiguration config)
    {
        var port = config.GetValue("SMTP_PORT", 587);
        // Encryption is required: 465 is TLS from the start, anything else must upgrade with STARTTLS
        // (no silent fallback to plain text). SMTP_SECURITY=none is only for a local test server.
        var security = config["SMTP_SECURITY"]?.Trim().ToLowerInvariant() switch
        {
            "none" => SecureSocketOptions.None,
            "ssl" => SecureSocketOptions.SslOnConnect,
            "starttls" => SecureSocketOptions.StartTls,
            _ => port == 465 ? SecureSocketOptions.SslOnConnect : SecureSocketOptions.StartTls,
        };
        return new SmtpOptions(config["SMTP_HOST"], port, config["SMTP_USER"], config["SMTP_PASSWORD"],
            config["SMTP_FROM"], config["SMTP_FROM_NAME"] ?? "Marketing Kanban", security);
    }
}
