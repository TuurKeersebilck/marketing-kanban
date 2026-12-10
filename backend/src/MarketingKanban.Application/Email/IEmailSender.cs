namespace MarketingKanban.Application.Email;

/// <summary>Hands one message to the mail server. Throws when it wasn't accepted; the outbox retries.</summary>
public interface IEmailSender
{
    /// <summary>False when SMTP isn't configured: the outbox then leaves mail pending instead of failing it.</summary>
    bool IsConfigured { get; }

    Task SendAsync(string to, string subject, string htmlBody, string textBody, CancellationToken cancellationToken);
}
