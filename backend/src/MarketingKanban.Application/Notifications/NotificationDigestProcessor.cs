using System.Globalization;
using MarketingKanban.Application.Abstractions;
using MarketingKanban.Application.Email;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace MarketingKanban.Application.Notifications;

/// <summary>
/// Turns pending notifications into emails (business-rules#Notifications): everything that waits for someone
/// goes out in one email over all their tickets (#262), <see cref="Window"/> after the first change, through the
/// outbox. A ticket they are mentioned on has an email and a window of its own: it asks them something, and
/// that shouldn't get lost in a list. Changes that come in after an email went start a new one. One instance
/// is assumed, like the outbox.
/// </summary>
public sealed class NotificationDigestProcessor(
    IAppDbContext db, EmailOutbox outbox, Branding branding, AppLinks links, TimeProvider time,
    NotificationPreferenceService preferences, ILogger<NotificationDigestProcessor> logger)
{
    /// <summary>How long the first change of an email waits for more.</summary>
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(5);

    /// <summary>Tickets shown in one email; the rest is a number.</summary>
    public const int MaxTickets = 25;

    /// <summary>People per pass.</summary>
    private const int BatchSize = 50;

    /// <summary>
    /// Changes that failed this many passes are dropped (logged), so they can't hold up the queue. On the last
    /// try each ticket goes on its own, so one that can't be sent doesn't take the others along.
    /// </summary>
    public const int MaxAttempts = 3;

    /// <summary>Workspace roles that see every board (Workspace Admin), from RolePermissions, not by name.</summary>
    private static readonly WorkspaceRole[] SeeEveryBoard = Enum.GetValues<WorkspaceRole>()
        .Where(r => RolePermissions.Grants(r, null, Permission.BoardView)).ToArray();

    private sealed record TicketInfo(Guid Id, string Prefix, int Number, string Title)
    {
        public string Key => Ticket.FormatKey(Prefix, Number);
        public string Name => $"{Key} {Title}";
        public string Path => $"/b/{Prefix}/{Key}";
    }

    /// <summary>Why a change isn't sent after all, for the log.</summary>
    private const string NotSentAfterAll = "deleted, unwatched, switched off or no longer sees the board";

    /// <summary>What someone gets to read about one ticket.</summary>
    private sealed record Update(TicketInfo Ticket, bool Watching, IReadOnlyList<PendingNotification> Changes)
    {
        public bool Has(NotificationEvent e) => Changes.Any(c => c.Event == e);
    }

    /// <summary>Sends every email whose first change is at least <see cref="Window"/> old. Returns how many it queued.</summary>
    public async Task<int> ProcessDueAsync(CancellationToken ct)
    {
        var cutoff = time.GetUtcNow() - Window;
        var recipients = await db.PendingNotifications.Where(n => n.CreatedAt <= cutoff)
            .GroupBy(n => n.RecipientId)
            // Whoever's email failed before goes last: they can't crowd out the rest of a batch.
            .OrderBy(g => g.Max(n => n.Attempts)).ThenBy(g => g.Min(n => n.CreatedAt))
            .Select(g => g.Key)
            .Take(BatchSize)
            .ToListAsync(ct);
        var queued = 0;
        foreach (var recipientId in recipients)
        {
            var waiting = db.PendingNotifications.Where(n => n.RecipientId == recipientId);
            HashSet<NotificationEvent> wanted;
            List<List<PendingNotification>> emails;
            try
            {
                var rows = await waiting.AsNoTracking().OrderBy(n => n.CreatedAt).ThenBy(n => n.Id).ToListAsync(ct);
                wanted = await WantedAsync(recipientId, rows, ct);
                emails = Emails(rows, wanted).Where(e => e[0].CreatedAt <= cutoff).ToList();
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                // Something that can't be read mustn't hold up other people either.
                await FailedAsync(recipientId, waiting.Where(n => n.CreatedAt <= cutoff), cutoff, ex, ct);
                continue;
            }
            foreach (var rows in emails)
            {
                try
                {
                    if (await SendAsync(recipientId, rows, wanted, ct))
                        queued++;
                }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    // One bad email mustn't hold up the others: tried again on the next passes, then dropped.
                    db.ChangeTracker.Clear();
                    var ids = rows.Select(n => n.Id).ToList();
                    await FailedAsync(recipientId, db.PendingNotifications.Where(n => ids.Contains(n.Id)), cutoff, ex, ct);
                }
                finally
                {
                    db.ChangeTracker.Clear();
                }
            }
        }
        return queued;
    }

    /// <summary>
    /// One person's waiting changes, oldest first, split into emails that each keep that order: a ticket with a
    /// mention (unless they switched those off), or on its last try, by itself, and all others together.
    /// </summary>
    private static IEnumerable<List<PendingNotification>> Emails(IEnumerable<PendingNotification> waiting, IReadOnlySet<NotificationEvent> wanted) =>
        waiting.GroupBy(n => n.TicketId)
            .GroupBy(t => t.Any(n => (n.Event == NotificationEvent.Mentioned && wanted.Contains(n.Event)) || n.Attempts >= MaxAttempts - 1)
                ? t.Key : (Guid?)null)
            .Select(email => email.SelectMany(t => t).OrderBy(n => n.CreatedAt).ThenBy(n => n.Id).ToList());

    /// <summary>Of the kinds of changes that wait, those they get by email now: they can have switched one off since.</summary>
    private async Task<HashSet<NotificationEvent>> WantedAsync(Guid recipientId, IEnumerable<PendingNotification> waiting, CancellationToken ct)
    {
        var wanted = new HashSet<NotificationEvent>();
        foreach (var e in waiting.Select(r => r.Event).Distinct())
            if ((await preferences.WhoWantsAsync([recipientId], e, ct)).Contains(recipientId))
                wanted.Add(e);
        return wanted;
    }

    /// <summary>
    /// Counts a try against these rows and drops them after the last. Not against a change that only went along with
    /// older ones: its own five minutes, and so its own tries, are still to come.
    /// </summary>
    private async Task FailedAsync(Guid recipientId, IQueryable<PendingNotification> rows, DateTimeOffset cutoff, Exception ex, CancellationToken ct)
    {
        await rows.Where(n => n.CreatedAt <= cutoff).ExecuteUpdateAsync(s => s.SetProperty(n => n.Attempts, n => n.Attempts + 1), ct);
        if (await rows.AnyAsync(n => n.Attempts >= MaxAttempts, ct))
        {
            var tickets = await rows.Select(n => n.TicketId).Distinct().ToListAsync(ct);
            var dropped = await rows.ExecuteDeleteAsync(ct);
            logger.LogError(ex, "Notification digest for {RecipientId} failed {Attempts} times; dropped {Count} changes on tickets {TicketIds}",
                recipientId, MaxAttempts, dropped, tickets);
        }
        else
            logger.LogWarning(ex, "Notification digest for {RecipientId} failed; trying again on the next pass", recipientId);
    }

    /// <summary>One email's changes: queued (what the recipient may still get, and wants), then deleted, in one save.</summary>
    private async Task<bool> SendAsync(Guid recipientId, IReadOnlyList<PendingNotification> rows, IReadOnlySet<NotificationEvent> wanted, CancellationToken ct)
    {
        var recipient = await db.Users.Where(u => u.Id == recipientId)
            .Select(u => new { u.Email, u.IsDisabled, SeesEveryBoard = SeeEveryBoard.Contains(u.WorkspaceRole) })
            .SingleAsync(ct);
        string? skipped = recipient.IsDisabled ? "disabled" : recipient.Email is not { Length: > 0 } ? "no email address" : null;
        var updates = skipped is null ? await UpdatesAsync(recipientId, recipient.SeesEveryBoard, rows, wanted, ct) : [];
        if (skipped is null && updates.Count == 0)
            skipped = NotSentAfterAll;

        var sent = false;
        if (skipped is null)
        {
            var content = await RenderAsync(updates, ct);
            // Named by the first change: a retry of this pass (the delete below failed) can't send it twice.
            sent = await outbox.EnqueueAsync($"notify:{recipientId}:{rows[0].Id}", recipient.Email!, content, ct);
            if (!sent)
                skipped = "already queued";
        }
        if (skipped is not null)
            logger.LogInformation("Dropped {Count} notifications for {RecipientId}: {Reason}", rows.Count, recipientId, skipped);
        else if (rows.Count - updates.Sum(u => u.Changes.Count) is > 0 and var left)
            logger.LogInformation("Left {Count} notifications out of an email for {RecipientId}: {Reason}", left, recipientId, NotSentAfterAll);
        db.PendingNotifications.RemoveRange(rows);
        await db.SaveChangesAsync(ct);
        return sent;
    }

    /// <summary>
    /// What may still be sent, per ticket, oldest first. Checked again now, not only when queued: a deleted ticket
    /// (#231; one saved at that same moment can be left), a board they can't see any more, and what someone
    /// unwatched or switched off in the last five minutes are left out. "Assigned you" and "mentioned you" don't
    /// need watching.
    /// </summary>
    private async Task<IReadOnlyList<Update>> UpdatesAsync(Guid recipientId, bool seesEveryBoard, IReadOnlyList<PendingNotification> rows,
        IReadOnlySet<NotificationEvent> wanted, CancellationToken ct)
    {
        var ids = rows.Select(r => r.TicketId).Distinct().ToList();
        var tickets = await db.Tickets
            .Where(t => ids.Contains(t.Id) && (seesEveryBoard || db.BoardMembers.Any(m => m.BoardId == t.BoardId && m.UserId == recipientId)))
            .Select(t => new TicketInfo(t.Id, t.Board.Prefix, t.Number, t.Title))
            .ToDictionaryAsync(t => t.Id, ct);
        var watched = (await db.TicketWatchers.Where(w => w.UserId == recipientId && ids.Contains(w.TicketId))
            .Select(w => w.TicketId).ToListAsync(ct)).ToHashSet();

        return rows
            .Where(r => tickets.ContainsKey(r.TicketId) && wanted.Contains(r.Event)
                && (watched.Contains(r.TicketId) || r.Event is NotificationEvent.Assigned or NotificationEvent.Mentioned))
            .GroupBy(r => r.TicketId)
            .Select(g => new Update(tickets[g.Key], watched.Contains(g.Key), g.ToList()))
            // Several changed at once have the same time.
            .OrderBy(u => u.Changes[0].CreatedAt).ThenBy(u => u.Ticket.Prefix, StringComparer.Ordinal).ThenBy(u => u.Ticket.Number)
            .ToList();
    }

    private async Task<EmailContent> RenderAsync(IReadOnlyList<Update> updates, CancellationToken ct)
    {
        var actorIds = updates.SelectMany(u => u.Changes).Select(c => c.ActorId).Distinct().ToList();
        var actors = await db.Users.Where(u => actorIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.DisplayName, ct);
        var zone = await TimeZoneAsync(ct);
        var brand = await branding.GetAsync(ct);
        List<string> Lines(Update update) => update.Changes.Select(c =>
            $"{actors.GetValueOrDefault(c.ActorId, "Someone")} {c.Text} ({TimeZoneInfo.ConvertTime(c.CreatedAt, zone).ToString("HH:mm", CultureInfo.InvariantCulture)})").ToList();
        const string settings = "Choose which emails you get in Settings, Notifications.";

        if (updates is [var one])
            return EmailTemplate.Render(brand, one.Ticket.Name,
                [one.Changes.Count == 1 ? $"An update to {one.Ticket.Name}:" : $"{one.Changes.Count} updates to {one.Ticket.Name}:", .. Lines(one)],
                new EmailAction($"Open {one.Ticket.Key}", links.Absolute(one.Ticket.Path)),
                $"You get this because you {Reason(one)} {one.Ticket.Key}. {settings}");

        // New work for the reader first, so it isn't what doesn't fit.
        var sections = updates.OrderByDescending(u => u.Has(NotificationEvent.Assigned)).Take(MaxTickets)
            .Select(u => new EmailSection(u.Ticket.Name, Lines(u), links.Absolute(u.Ticket.Path))).ToList();
        var more = updates.Count - sections.Count;
        if (more > 0)
            sections.Add(new EmailSection($"And {more} more {(more == 1 ? "ticket" : "tickets")}", ["The bell in the app shows your latest notifications."]));
        var reason = updates.All(u => u.Watching) ? "watch these tickets"
            : updates.Any(u => u.Watching) ? "watch these tickets or were assigned to them"
            : "were assigned to these tickets";
        return EmailTemplate.Render(brand, $"{updates.Count} tickets updated", [$"There are updates to {updates.Count} tickets:"],
            new EmailAction("Open Marketing Kanban", links.Home()), $"You get this because you {reason}. {settings}", sections: sections);
    }

    private TimeZoneInfo? _zone;

    private async Task<TimeZoneInfo> TimeZoneAsync(CancellationToken ct)
    {
        if (_zone is not null)
            return _zone;
        var id = await db.Workspaces.Where(w => w.Id == Workspace.SingletonId).Select(w => w.TimeZone).SingleAsync(ct);
        return _zone = TimeZoneInfo.TryFindSystemTimeZoneById(id, out var zone) ? zone : TimeZoneInfo.Utc;
    }

    /// <summary>Why someone gets an email about one ticket: watching, or else what it holds that needs no watching.</summary>
    private static string Reason(Update update)
    {
        if (update.Watching)
            return "watch";
        var mentioned = update.Has(NotificationEvent.Mentioned);
        var assigned = update.Has(NotificationEvent.Assigned);
        return mentioned && assigned ? "were mentioned on and assigned to" : mentioned ? "were mentioned on" : "were assigned to";
    }
}
