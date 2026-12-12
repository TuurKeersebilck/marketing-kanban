using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using MarketingKanban.Application.Abstractions;
using MarketingKanban.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace MarketingKanban.Application.Notifications;

/// <summary>
/// Queues a ticket change for its watchers (business-rules#Notifications): recipients are the watchers,
/// never the person who made the change, only enabled users, and only those whose preferences want this
/// event. Adds rows to the caller's unit of work: they commit with the change or not at all. Sending is
/// the digest's job (<see cref="NotificationDigestProcessor"/>), never the request's.
/// </summary>
public sealed partial class TicketNotifier(IAppDbContext db, ICurrentUser currentUser, TimeProvider time,
    NotificationPreferenceService preferences)
{
    /// <param name="text">What happened, after the actor's name ("moved it from To Do to In Progress").</param>
    /// <param name="onlyTo">For "assigned to you": that person instead of every watcher.</param>
    /// <param name="except">People who already get something about the same change (a mention), so they don't get it twice.</param>
    public async Task QueueAsync(Guid ticketId, NotificationEvent notificationEvent, string text, CancellationToken ct,
        Guid? onlyTo = null, IReadOnlyCollection<Guid>? except = null)
    {
        var candidates = onlyTo is { } one
            ? db.Users.Where(u => u.Id == one)
            : db.Users.Where(u => db.TicketWatchers.Any(w => w.TicketId == ticketId && w.UserId == u.Id));
        if (except is { Count: > 0 })
            candidates = candidates.Where(u => !except.Contains(u.Id));
        await AddAsync(ticketId, notificationEvent, text, candidates, ct);
    }

    /// <summary>
    /// To these people whether or not they watch (mentions, #94), minus the actor and disabled accounts, and
    /// only those whose preferences want it. Returns who got a row.
    /// </summary>
    public Task<IReadOnlyList<Guid>> QueueToAsync(Guid ticketId, NotificationEvent notificationEvent, string text,
        IReadOnlyCollection<Guid> recipients, CancellationToken ct) =>
        recipients.Count == 0
            ? Task.FromResult<IReadOnlyList<Guid>>([])
            : AddAsync(ticketId, notificationEvent, text, db.Users.Where(u => recipients.Contains(u.Id)), ct);

    private async Task<IReadOnlyList<Guid>> AddAsync(Guid ticketId, NotificationEvent notificationEvent, string text,
        IQueryable<User> candidates, CancellationToken ct)
    {
        var actorId = currentUser.UserId!.Value;
        var recipients = await candidates.Where(u => u.Id != actorId && !u.IsDisabled).Select(u => u.Id).ToListAsync(ct);
        var wanted = await preferences.WhoWantsAsync(recipients, notificationEvent, ct);
        text = Cut(text, PendingNotification.MaxTextLength);
        var now = time.GetUtcNow();
        var queued = recipients.Where(wanted.Contains).ToList();
        foreach (var recipient in queued)
            db.PendingNotifications.Add(new PendingNotification
            {
                Id = Guid.NewGuid(), TicketId = ticketId, RecipientId = recipient, ActorId = actorId,
                Event = notificationEvent, Text = text, CreatedAt = now,
            });
        return queued;
    }

    /// <summary>"12 Dec 2026", the same in every mail whatever the server's culture.</summary>
    public static string Day(DateOnly? date) => date?.ToString("d MMM yyyy", CultureInfo.InvariantCulture) ?? "none";

    /// <summary>"changed the due date from 12 Dec 2026 to 18 Dec 2026", "set the due date to …", "removed the due date".</summary>
    public static string DueDateText(DateOnly? from, DateOnly? to) =>
        to is null ? "removed the due date"
        : from is null ? $"set the due date to {Day(to)}"
        : $"changed the due date from {Day(from)} to {Day(to)}";

    /// <summary>A comment's text for an email: tags gone, entities decoded, at most <paramref name="max"/> characters.</summary>
    public static string Excerpt(string html, int max = 200)
    {
        var text = WebUtility.HtmlDecode(Tag().Replace(html, " "));
        text = Space().Replace(text, " ").Trim();
        return Cut(text, max);
    }

    /// <summary>At most <paramref name="max"/> characters, ending in an ellipsis when cut; never splits an emoji's surrogate pair.</summary>
    private static string Cut(string text, int max)
    {
        if (text.Length <= max)
            return text;
        var end = max - 1;
        if (char.IsLowSurrogate(text[end]))
            end--;
        return text[..end].TrimEnd() + "…";
    }

    [GeneratedRegex("<[^>]*>")]
    private static partial Regex Tag();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Space();
}
