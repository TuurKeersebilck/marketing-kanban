using MarketingKanban.Application.Abstractions;
using MarketingKanban.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace MarketingKanban.Application.Email;

/// <summary>
/// Queues mail. It only adds the row: the caller's SaveChangesAsync commits it together with the
/// change that caused it, so a rolled-back change sends nothing.
/// </summary>
public sealed class EmailOutbox(IAppDbContext db, TimeProvider time)
{
    /// <summary>
    /// Queues the email unless one with this dedupe key already exists (queued, sent or failed).
    /// Returns false when it was a duplicate. Two concurrent requests with the same key can both pass
    /// this check; the unique index then makes the second caller's SaveChangesAsync throw, rolling back
    /// its change too. Pick keys per event so that only true duplicates collide.
    /// </summary>
    public async Task<bool> EnqueueAsync(string dedupeKey, string to, EmailContent content, CancellationToken cancellationToken)
    {
        if (db.EmailMessages.Local.Any(m => m.DedupeKey == dedupeKey)
            || await db.EmailMessages.AnyAsync(m => m.DedupeKey == dedupeKey, cancellationToken))
            return false;

        var now = time.GetUtcNow();
        db.EmailMessages.Add(new EmailMessage
        {
            Id = Guid.NewGuid(),
            DedupeKey = dedupeKey,
            To = to,
            Subject = content.Subject,
            HtmlBody = content.Html,
            TextBody = content.Text,
            CreatedAt = now,
            NextAttemptAt = now,
        });
        return true;
    }
}
