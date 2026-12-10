using MailKit.Net.Smtp;
using MarketingKanban.Application.Email;
using MimeKit;

namespace MarketingKanban.Infrastructure.Email;

/// <summary>One SMTP connection per message: simple, and our volume is small.</summary>
public sealed class SmtpEmailSender(SmtpOptions options) : IEmailSender
{
    public bool IsConfigured => options.IsConfigured;

    public async Task SendAsync(string to, string subject, string htmlBody, string textBody, CancellationToken cancellationToken)
    {
        if (!options.IsConfigured)
            throw new InvalidOperationException("SMTP is not configured.");

        var message = new MimeMessage();
        message.From.Add(new MailboxAddress(options.FromName, options.From!));
        if (!MailboxAddress.TryParse(to, out var recipient))
            throw new PermanentEmailFailure($"'{to}' is not a valid email address.");
        message.To.Add(recipient);
        message.Subject = subject;
        message.Body = new BodyBuilder { HtmlBody = htmlBody, TextBody = textBody }.ToMessageBody();

        try
        {
            await SendWithNewConnectionAsync(message, cancellationToken);
        }
        catch (SmtpCommandException ex) when ((int)ex.StatusCode >= 500)
        {
            // 5xx: the server refuses this message for good (unknown recipient, policy). Retrying won't help.
            throw new PermanentEmailFailure($"Rejected by the mail server ({(int)ex.StatusCode}): {ex.Message}", ex);
        }
    }

    private async Task SendWithNewConnectionAsync(MimeMessage message, CancellationToken cancellationToken)
    {
        using var client = new SmtpClient { Timeout = 30_000 };
        await client.ConnectAsync(options.Host!, options.Port, options.Security, cancellationToken);
        if (!string.IsNullOrEmpty(options.User))
            await client.AuthenticateAsync(options.User, options.Password ?? "", cancellationToken);
        // MailKit 5: sending takes a request object.
        await client.SendAsync(new SmtpSendRequest(message), cancellationToken);
        await client.DisconnectAsync(true, cancellationToken);
    }
}
