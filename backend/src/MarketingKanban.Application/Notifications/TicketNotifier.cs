using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using MarketingKanban.Application.Abstractions;
using MarketingKanban.Application.Authorization;
using MarketingKanban.Application.Realtime;
using MarketingKanban.Domain.Entities;
using MarketingKanban.Domain.Exceptions;
using Microsoft.EntityFrameworkCore;

namespace MarketingKanban.Application.Notifications;

/// <summary>
/// Notifies about a ticket change (business-rules#Notifications): recipients are the watchers, never the
/// person who made the change, only enabled users. Everyone gets it under the bell (#95); only those whose
/// preferences want this event also get it by email. Adds rows to the caller's unit of work: they commit
/// with the change or not at all. Sending mail is the digest's job (<see cref="NotificationDigestProcessor"/>);
/// the bell rings once the request succeeded (<see cref="InboxSignals"/>).
/// </summary>
public sealed partial class TicketNotifier(IAppDbContext db, ICurrentUser currentUser, TimeProvider time,
    NotificationPreferenceService preferences, InboxSignals signals)
{
    /// <summary>Who got something, per channel.</summary>
    public sealed record Delivered(IReadOnlyList<Guid> InApp, IReadOnlyList<Guid> Email)
    {
        public static readonly Delivered None = new([], []);
    }

    /// <param name="text">What happened, after the actor's name ("moved it from To Do to In Progress").</param>
    /// <param name="onlyTo">For "assigned to you": that person instead of every watcher.</param>
    /// <param name="commentId">The comment it is about: the notification goes when the comment does.</param>
    /// <param name="already">Who already got something about the same change (a mention), per channel, so nobody gets it twice there.</param>
    public async Task QueueAsync(Guid ticketId, NotificationEvent notificationEvent, string text, CancellationToken ct,
        Guid? onlyTo = null, Delivered? already = null, Guid? commentId = null)
    {
        var candidates = onlyTo is { } one
            ? db.Users.Where(u => u.Id == one)
            : db.Users.Where(u => db.TicketWatchers.Any(w => w.TicketId == ticketId && w.UserId == u.Id));
        await AddAsync(ticketId, notificationEvent, text, candidates, already ?? Delivered.None, commentId, ct);
    }

    /// <summary>To these people whether or not they watch (mentions, #94), minus the actor and disabled accounts.</summary>
    public Task<Delivered> QueueToAsync(Guid ticketId, NotificationEvent notificationEvent, string text,
        IReadOnlyCollection<Guid> recipients, CancellationToken ct, Guid? commentId = null) =>
        recipients.Count == 0
            ? Task.FromResult(Delivered.None)
            : AddAsync(ticketId, notificationEvent, text, db.Users.Where(u => recipients.Contains(u.Id)), Delivered.None, commentId, ct);

    private async Task<Delivered> AddAsync(Guid ticketId, NotificationEvent notificationEvent, string text,
        IQueryable<User> candidates, Delivered already, Guid? commentId, CancellationToken ct)
    {
        var actorId = currentUser.UserId!.Value;
        // Only people who can see the board now (enabled members, Workspace Admins): a watcher who left it
        // gets nothing, so nothing from that time shows up if they come back.
        // Deleted since the caller checked it (someone else, at the same moment): the 404 the caller would give.
        var boardId = await db.Tickets.Where(t => t.Id == ticketId).Select(t => (Guid?)t.BoardId).SingleOrDefaultAsync(ct)
            ?? throw new NotFoundException("TICKET_NOT_FOUND", "Ticket not found.");
        var canSee = Assignees.Assignable(db, boardId);
        var recipients = await candidates.Where(u => u.Id != actorId && canSee.Any(s => s.Id == u.Id))
            .Select(u => u.Id).ToListAsync(ct);
        var wanted = await preferences.WhoWantsAsync(recipients, notificationEvent, ct);
        text = Cut(text, PendingNotification.MaxTextLength);
        var now = time.GetUtcNow();
        var inApp = recipients.Except(already.InApp).ToList();
        foreach (var recipient in inApp)
            db.InboxItems.Add(new InboxItem
            {
                Id = Guid.NewGuid(), TicketId = ticketId, RecipientId = recipient, ActorId = actorId,
                Event = notificationEvent, CommentId = commentId, Text = text, CreatedAt = now,
            });
        signals.Add(inApp);
        var email = recipients.Where(wanted.Contains).Except(already.Email).ToList();
        foreach (var recipient in email)
            db.PendingNotifications.Add(new PendingNotification
            {
                Id = Guid.NewGuid(), TicketId = ticketId, RecipientId = recipient, ActorId = actorId,
                Event = notificationEvent, CommentId = commentId, Text = text, CreatedAt = now,
            });
        return new Delivered(inApp, email);
    }

    /// <summary>An edited comment: what is under the bell, and in mail that still has to go out, gets the new text (#216).</summary>
    public async Task UpdateCommentAsync(Guid commentId, string body, CancellationToken ct)
    {
        foreach (var e in new[] { NotificationEvent.Commented, NotificationEvent.Mentioned })
        {
            var text = CommentText(e, body);
            await db.InboxItems.Where(i => i.CommentId == commentId && i.Event == e).ExecuteUpdateAsync(s => s.SetProperty(i => i.Text, text), ct);
            await db.PendingNotifications.Where(n => n.CommentId == commentId && n.Event == e).ExecuteUpdateAsync(s => s.SetProperty(n => n.Text, text), ct);
        }
        signals.Add(await InBellOfAsync(commentId, ct));
    }

    /// <summary>
    /// Of these people mentioned in a comment, who wasn't told by email: it still has to go out, or they switched it off
    /// and only have it under the bell. The others aren't told a second time.
    /// </summary>
    public async Task<IReadOnlyCollection<Guid>> NotToldYetAsync(Guid commentId, IReadOnlyCollection<Guid> userIds, CancellationToken ct)
    {
        if (userIds.Count == 0)
            return [];
        var byMail = await preferences.WhoWantsAsync(userIds, NotificationEvent.Mentioned, ct);
        var waiting = await db.PendingNotifications
            .Where(n => n.CommentId == commentId && n.Event == NotificationEvent.Mentioned && userIds.Contains(n.RecipientId))
            .Select(n => n.RecipientId).ToListAsync(ct);
        return userIds.Where(id => waiting.Contains(id) || !byMail.Contains(id)).ToList();
    }

    /// <summary>
    /// Mentions taken out of a comment: their "mentioned you" leaves the bell and the mail that still has to go out.
    /// It would quote a text that doesn't mention them. For a watcher it becomes "commented", which the mention replaced,
    /// unless they got that as well. Call it before <see cref="UpdateCommentAsync"/>, which writes the texts.
    /// </summary>
    public async Task WithdrawMentionsAsync(Guid ticketId, Guid commentId, IReadOnlyCollection<Guid> userIds, CancellationToken ct)
    {
        var bell = db.InboxItems.Where(i => i.CommentId == commentId && i.Event == NotificationEvent.Mentioned && userIds.Contains(i.RecipientId));
        var mail = db.PendingNotifications.Where(n => n.CommentId == commentId && n.Event == NotificationEvent.Mentioned && userIds.Contains(n.RecipientId));

        var watching = await db.TicketWatchers.Where(w => w.TicketId == ticketId && userIds.Contains(w.UserId)
                && !db.InboxItems.Any(i => i.CommentId == commentId && i.Event == NotificationEvent.Commented && i.RecipientId == w.UserId))
            .Select(w => w.UserId).ToListAsync(ct);
        if (watching.Count > 0)
        {
            var byMail = (await preferences.WhoWantsAsync(watching, NotificationEvent.Commented, ct)).ToList();
            await bell.Where(i => watching.Contains(i.RecipientId)).ExecuteUpdateAsync(s => s.SetProperty(i => i.Event, NotificationEvent.Commented), ct);
            await mail.Where(n => byMail.Contains(n.RecipientId)).ExecuteUpdateAsync(s => s.SetProperty(n => n.Event, NotificationEvent.Commented), ct);
        }
        await bell.ExecuteDeleteAsync(ct);
        await mail.ExecuteDeleteAsync(ct);
        signals.Add(userIds);
    }

    /// <summary>
    /// A deleted ticket, or one deleted comment on it: what it notified leaves the bell and the mail that still has to go
    /// out. For good: when it is put back (#231), old news doesn't come up again.
    /// </summary>
    public async Task WithdrawAsync(Guid ticketId, Guid? commentId, CancellationToken ct)
    {
        var bell = db.InboxItems.WithDeleted().Where(i => i.TicketId == ticketId && (commentId == null || i.CommentId == commentId));
        var people = await bell.Select(i => i.RecipientId).Distinct().ToListAsync(ct);
        await bell.ExecuteDeleteAsync(ct);
        await db.PendingNotifications.Where(n => n.TicketId == ticketId && (commentId == null || n.CommentId == commentId)).ExecuteDeleteAsync(ct);
        signals.Add(people);
    }

    /// <summary>Whose bell shows something about this comment.</summary>
    private Task<List<Guid>> InBellOfAsync(Guid commentId, CancellationToken ct) =>
        db.InboxItems.Where(i => i.CommentId == commentId).Select(i => i.RecipientId).Distinct().ToListAsync(ct);

    public static string CommentText(NotificationEvent notificationEvent, string body) =>
        $"{(notificationEvent == NotificationEvent.Mentioned ? "mentioned you" : "commented")}: “{Excerpt(body)}”";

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
