using MarketingKanban.Application.Abstractions;
using MarketingKanban.Application.Auth;
using MarketingKanban.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace MarketingKanban.Application.Email;

/// <summary>
/// One pass of the outbox worker: send what is due, back off on failure, give up after
/// <see cref="MaxAttempts"/> (or at once on a <see cref="PermanentEmailFailure"/>), and delete sent
/// and failed mail after <see cref="KeepFor"/>. Mail to a disabled account is never sent, also when it
/// was queued before the account was disabled: it is marked Skipped. A message that is sent, failed or skipped loses its
/// bodies in the same save: they can hold personal data and links with tokens, which would end up in every backup (#233).
/// The address, subject and time stay, to see whether something went out. Assumes one API instance.
/// Delivery is at least once: if the database fails right after the SMTP server accepted a mail,
/// the row stays Pending and the mail is sent again on a later pass.
/// </summary>
public sealed class EmailOutboxProcessor(
    IAppDbContext db,
    IEmailSender sender,
    TimeProvider time,
    ILogger<EmailOutboxProcessor> logger)
{
    public const int MaxAttempts = 8;
    public const int BatchSize = 20;
    public static readonly TimeSpan KeepFor = TimeSpan.FromDays(30);

    /// <summary>Waits after attempt 1, 2, ...: about 11 hours in total before giving up.</summary>
    private static readonly TimeSpan[] Backoff =
    [
        TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(15), TimeSpan.FromMinutes(30),
        TimeSpan.FromHours(1), TimeSpan.FromHours(2), TimeSpan.FromHours(7),
    ];

    public static TimeSpan DelayAfter(int attempts) => Backoff[Math.Clamp(attempts - 1, 0, Backoff.Length - 1)];

    /// <summary>Returns how many messages were sent in this pass.</summary>
    public async Task<int> ProcessDueAsync(CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();

        // Retention first: it must also happen while SMTP isn't configured.
        await db.EmailMessages
            .Where(m => (m.Status == EmailStatus.Sent && m.SentAt < now - KeepFor)
                        || ((m.Status == EmailStatus.Failed || m.Status == EmailStatus.Skipped) && m.CreatedAt < now - KeepFor))
            .ExecuteDeleteAsync(cancellationToken);

        if (!sender.IsConfigured)
            return 0;

        var due = await db.EmailMessages
            .Where(m => m.Status == EmailStatus.Pending && m.NextAttemptAt <= now)
            .OrderBy(m => m.NextAttemptAt)
            .Take(BatchSize)
            .ToListAsync(cancellationToken);

        var recipients = due.Select(m => PasswordRules.Normalize(m.To)).Distinct().ToList();
        var disabled = (await db.Users.AsNoTracking()
                .Where(u => u.IsDisabled && recipients.Contains(u.NormalizedEmail!))
                .Select(u => u.NormalizedEmail!)
                .ToListAsync(cancellationToken))
            .ToHashSet();

        var sent = 0;
        foreach (var message in due)
        {
            if (disabled.Contains(PasswordRules.Normalize(message.To)))
            {
                Finish(message, EmailStatus.Skipped);
                logger.LogInformation("Skipped email {EmailId} ({DedupeKey}): recipient is disabled", message.Id, message.DedupeKey);
                // Frees the dedupe key: once the account is enabled again, the same event can queue its mail.
                message.DedupeKey = $"skipped:{message.Id}";
                message.LastError = "The recipient's account is disabled.";
                await db.SaveChangesAsync(cancellationToken);
                continue;
            }

            message.Attempts++;
            try
            {
                await sender.SendAsync(message.To, message.Subject, message.HtmlBody, message.TextBody, cancellationToken);
                Finish(message, EmailStatus.Sent);
                message.SentAt = time.GetUtcNow();
                message.LastError = null;
                sent++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                message.LastError = Truncate(ex.Message, 1000);
                if (ex is PermanentEmailFailure || message.Attempts >= MaxAttempts)
                {
                    Finish(message, EmailStatus.Failed);
                    logger.LogError(ex, "Gave up on email {EmailId} ({DedupeKey}) after {Attempts} attempts",
                        message.Id, message.DedupeKey, message.Attempts);
                }
                else
                {
                    message.NextAttemptAt = time.GetUtcNow() + DelayAfter(message.Attempts);
                    logger.LogWarning("Email {EmailId} failed (attempt {Attempts}), retrying at {NextAttemptAt}: {Error}",
                        message.Id, message.Attempts, message.NextAttemptAt, message.LastError);
                }
            }

            // Saved per message: a crash halfway through doesn't resend the mails already sent.
            await db.SaveChangesAsync(cancellationToken);
        }

        return sent;
    }

    /// <summary>It will not be sent (again), so nothing needs the text anymore.</summary>
    private static void Finish(EmailMessage message, EmailStatus status)
    {
        message.Status = status;
        message.HtmlBody = "";
        message.TextBody = "";
    }

    private static string Truncate(string value, int max) => value.Length <= max ? value : value[..max];
}
