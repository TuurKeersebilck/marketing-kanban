using MarketingKanban.Application.Abstractions;
using MarketingKanban.Application.Authorization;
using MarketingKanban.Application.Email;
using MarketingKanban.Application.Realtime;
using MarketingKanban.Application.Workspaces;
using MarketingKanban.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace MarketingKanban.Application.Notifications;

/// <summary>
/// Due-date reminders (business-rules#Reminders): due tomorrow, due today, and overdue (once), from
/// <see cref="SendFrom"/> workspace time, to a ticket's assignees and, when they chose it, its watchers.
/// Never for Done or archived tickets, or on archived boards. Each reminder goes once per ticket, person,
/// kind and due date (<see cref="SentReminder"/>'s key), so a new due date re-arms them. Every reminder goes
/// under the bell (#95); a person gets one email per pass with the reminders their preferences want, queued
/// in the outbox with the rows that record them.
/// </summary>
public sealed class ReminderProcessor(
    IAppDbContext db, WorkspaceClock clock, TimeProvider time, NotificationPreferenceService preferences,
    EmailOutbox outbox, Branding branding, AppLinks links, IInboxEvents inboxEvents, ILogger<ReminderProcessor> logger)
{
    /// <summary>Workspace time from which a day's reminders go out (after the 06:00 recurring tickets).</summary>
    public static readonly TimeOnly SendFrom = new(7, 0);

    /// <summary>Overdue reminders only for due dates this recent: no flood for tickets forgotten long ago.</summary>
    public const int OverdueWindowDays = 7;

    private static readonly NotificationEvent[] Kinds = [NotificationEvent.Overdue, NotificationEvent.DueToday, NotificationEvent.DueTomorrow];

    private sealed record Due(Guid TicketId, Guid BoardId, string Prefix, int Number, string Title, DateOnly DueDate, NotificationEvent Kind);

    /// <summary>Sends what is due. Returns how many emails it queued.</summary>
    public async Task<int> ProcessAsync(CancellationToken ct)
    {
        var zone = await clock.ZoneAsync(ct);
        var local = TimeZoneInfo.ConvertTime(time.GetUtcNow(), zone);
        if (TimeOnly.FromDateTime(local.DateTime) < SendFrom)
            return 0;
        var today = DateOnly.FromDateTime(local.DateTime);
        var tomorrow = today.AddDays(1);
        var oldest = today.AddDays(-OverdueWindowDays);

        var tickets = await db.Tickets.AsNoTracking()
            .Where(t => !t.IsArchived && t.CompletedAt == null && !t.Board.IsArchived
                        && t.DueDate != null && t.DueDate >= oldest && t.DueDate <= tomorrow)
            .Select(t => new { t.Id, t.BoardId, t.Board.Prefix, t.Number, t.Title, DueDate = t.DueDate!.Value })
            .ToListAsync(ct);
        if (tickets.Count == 0)
            return 0;
        var due = tickets.Select(t => new Due(t.Id, t.BoardId, t.Prefix, t.Number, t.Title, t.DueDate,
            t.DueDate == tomorrow ? NotificationEvent.DueTomorrow : t.DueDate == today ? NotificationEvent.DueToday : NotificationEvent.Overdue)).ToList();
        var ids = due.Select(d => d.TicketId).ToList();

        var assignees = await db.TicketAssignees.Where(a => ids.Contains(a.TicketId)).Select(a => new { a.TicketId, a.UserId }).ToListAsync(ct);
        var watchers = await db.TicketWatchers.Where(w => ids.Contains(w.TicketId)).Select(w => new { w.TicketId, w.UserId }).ToListAsync(ct);
        var sent = (await db.SentReminders.Where(r => ids.Contains(r.TicketId))
                .Select(r => new { r.TicketId, r.UserId, r.Kind, r.DueDate }).ToListAsync(ct))
            .Select(r => (r.TicketId, r.UserId, r.Kind, r.DueDate)).ToHashSet();
        var people = assignees.Select(a => a.UserId).Concat(watchers.Select(w => w.UserId)).Distinct().ToList();
        var wantsWatched = await preferences.WhoWantsAsync(people, NotificationEvent.RemindersForWatched, ct);
        var wants = new Dictionary<NotificationEvent, IReadOnlySet<Guid>>();
        foreach (var kind in Kinds)
            wants[kind] = await preferences.WhoWantsAsync(people, kind, ct);
        // Who may get mail about a board: enabled, and still able to see it.
        var canSee = new Dictionary<Guid, HashSet<Guid>>();
        foreach (var boardId in due.Select(d => d.BoardId).Distinct())
            canSee[boardId] = (await Assignees.Assignable(db, boardId).Where(u => people.Contains(u.Id)).Select(u => u.Id).ToListAsync(ct)).ToHashSet();

        var perUser = new Dictionary<Guid, List<Due>>();
        foreach (var d in due)
        {
            var recipients = assignees.Where(a => a.TicketId == d.TicketId).Select(a => a.UserId)
                .Concat(watchers.Where(w => w.TicketId == d.TicketId).Select(w => w.UserId).Where(wantsWatched.Contains))
                .Distinct()
                .Where(u => canSee[d.BoardId].Contains(u) && !sent.Contains((d.TicketId, u, d.Kind, d.DueDate)));
            foreach (var userId in recipients)
                (perUser.TryGetValue(userId, out var list) ? list : perUser[userId] = []).Add(d);
        }

        var queued = 0;
        foreach (var (userId, items) in perUser)
        {
            try
            {
                if (await SendAsync(userId, items, wants, today, ct))
                    queued++;
            }
            catch (DbUpdateException ex) when (db.IsUniqueViolation(ex))
            {
                // Another instance sent some of these at the same moment: send the rest, once.
                db.ChangeTracker.Clear();
                var done = (await db.SentReminders.Where(r => r.UserId == userId)
                        .Select(r => new { r.TicketId, r.Kind, r.DueDate }).ToListAsync(ct))
                    .Select(r => (r.TicketId, r.Kind, r.DueDate)).ToHashSet();
                var rest = items.Where(i => !done.Contains((i.TicketId, i.Kind, i.DueDate))).ToList();
                try
                {
                    if (rest.Count > 0 && await SendAsync(userId, rest, wants, today, ct))
                        queued++;
                }
                catch (DbUpdateException again) when (db.IsUniqueViolation(again))
                {
                    // Raced again: the next pass sends what is still left.
                }
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                logger.LogError(ex, "Reminders for {UserId} failed; trying again on the next pass", userId);
            }
            finally
            {
                db.ChangeTracker.Clear();
            }
        }
        return queued;
    }

    /// <summary>
    /// Puts the reminders under the bell, records them, and emails the ones wanted. Returns whether an email was queued.
    /// </summary>
    private async Task<bool> SendAsync(Guid userId, List<Due> all, IReadOnlyDictionary<NotificationEvent, IReadOnlySet<Guid>> wants,
        DateOnly today, CancellationToken ct)
    {
        // Deleted since this pass read them (#231): its row is still there, so no foreign key stops it.
        var ids = all.Select(d => d.TicketId).ToList();
        var there = await db.Tickets.Where(t => ids.Contains(t.Id)).Select(t => t.Id).ToListAsync(ct);
        all = all.Where(d => there.Contains(d.TicketId)).ToList();
        if (all.Count == 0)
            return false;
        var now = time.GetUtcNow();
        foreach (var d in all)
        {
            db.SentReminders.Add(new SentReminder { TicketId = d.TicketId, UserId = userId, Kind = d.Kind, DueDate = d.DueDate, SentAt = now });
            db.InboxItems.Add(new InboxItem
            {
                Id = Guid.NewGuid(), RecipientId = userId, TicketId = d.TicketId, Event = d.Kind, CreatedAt = now,
                Text = d.Kind switch
                {
                    NotificationEvent.Overdue => $"Overdue: was due {TicketNotifier.Day(d.DueDate)}",
                    NotificationEvent.DueToday => "Due today",
                    _ => "Due tomorrow",
                },
            });
        }
        var items = all.Where(d => wants[d.Kind].Contains(userId)).ToList();
        var email = items.Count == 0 ? null : await db.Users.Where(u => u.Id == userId).Select(u => u.Email).SingleAsync(ct);
        if (email is not { Length: > 0 })
        {
            // Under the bell only (no email wanted, or no address).
            await db.SaveChangesAsync(ct);
            await inboxEvents.ChangedAsync([userId], CancellationToken.None);
            return false;
        }

        var lines = new List<string>();
        foreach (var kind in Kinds)
        {
            var ofKind = items.Where(i => i.Kind == kind).OrderBy(i => i.DueDate).ThenBy(i => i.Prefix).ThenBy(i => i.Number).ToList();
            if (ofKind.Count == 0)
                continue;
            lines.Add(kind switch
            {
                NotificationEvent.Overdue => "Overdue:",
                NotificationEvent.DueToday => "Due today:",
                _ => "Due tomorrow:",
            });
            lines.AddRange(ofKind.Select(i =>
            {
                var key = Ticket.FormatKey(i.Prefix, i.Number);
                var when = kind == NotificationEvent.Overdue ? $" (due {TicketNotifier.Day(i.DueDate)})" : "";
                return $"{key} {i.Title}{when}: {links.Absolute($"/b/{i.Prefix}/{key}")}";
            }));
        }
        var first = items.OrderBy(i => Array.IndexOf(Kinds, i.Kind)).First();
        var firstKey = Ticket.FormatKey(first.Prefix, first.Number);
        var subject = items.Count == 1
            ? first.Kind switch
            {
                NotificationEvent.Overdue => $"Overdue: {firstKey} {first.Title}",
                NotificationEvent.DueToday => $"Due today: {firstKey} {first.Title}",
                _ => $"Due tomorrow: {firstKey} {first.Title}",
            }
            : $"{items.Count} tickets need your attention";
        var content = EmailTemplate.Render(await branding.GetAsync(ct), subject, lines,
            items.Count == 1 ? new EmailAction($"Open {firstKey}", links.Absolute($"/b/{first.Prefix}/{firstKey}")) : new EmailAction("Open Marketing Kanban", links.Home()),
            "Choose which reminders you get in Settings, Notifications.");
        // The rows above make a retry of this pass find nothing to send; the key only guards the same save.
        await outbox.EnqueueAsync($"reminders:{userId}:{today:yyyyMMdd}:{Guid.NewGuid():N}", email, content, ct);
        await db.SaveChangesAsync(ct);
        await inboxEvents.ChangedAsync([userId], CancellationToken.None);
        return true;
    }
}
