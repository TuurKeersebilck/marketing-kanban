using MarketingKanban.Application.Abstractions;
using MarketingKanban.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace MarketingKanban.Application.Email;

/// <summary>
/// One pass of the outbox worker: send what is due, back off on failure, give up after
/// <see cref="MaxAttempts"/>, and delete sent mail after <see cref="KeepSentFor"/> (bodies can hold
/// personal data). Assumes one API instance, like the rest of the app.
/// </summary>
public sealed class EmailOutboxProcessor(
    IAppDbContext db,
    IEmailSender sender,
    TimeProvider time,
    ILogger<EmailOutboxProcessor> logger)
{
    public const int MaxAttempts = 8;
    public const int BatchSize = 20;
    public static readonly TimeSpan KeepSentFor = TimeSpan.FromDays(30);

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
        if (!sender.IsConfigured)
            return 0;

        var now = time.GetUtcNow();
        var due = await db.EmailMessages
            .Where(m => m.Status == EmailStatus.Pending && m.NextAttemptAt <= now)
            .OrderBy(m => m.NextAttemptAt)
            .Take(BatchSize)
            .ToListAsync(cancellationToken);

        var sent = 0;
        foreach (var message in due)
        {
            message.Attempts++;
            try
            {
                await sender.SendAsync(message.To, message.Subject, message.HtmlBody, message.TextBody, cancellationToken);
                message.Status = EmailStatus.Sent;
                message.SentAt = time.GetUtcNow();
                message.LastError = null;
                sent++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                message.LastError = Truncate(ex.Message, 1000);
                if (message.Attempts >= MaxAttempts)
                {
                    message.Status = EmailStatus.Failed;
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

        await db.EmailMessages
            .Where(m => m.Status == EmailStatus.Sent && m.SentAt < now - KeepSentFor)
            .ExecuteDeleteAsync(cancellationToken);

        return sent;
    }

    private static string Truncate(string value, int max) => value.Length <= max ? value : value[..max];
}
