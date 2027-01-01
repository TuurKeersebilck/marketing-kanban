using System.Net;
using System.Text.RegularExpressions;
using MarketingKanban.Application.Abstractions;
using MarketingKanban.Application.Calendars;
using MarketingKanban.Application.Activity;
using MarketingKanban.Application.Auth;
using MarketingKanban.Application.Authorization;
using MarketingKanban.Application.Boards;
using MarketingKanban.Application.Comments;
using MarketingKanban.Application.Invites;
using MarketingKanban.Application.Notifications;
using MarketingKanban.Application.Recurring;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;
using MarketingKanban.Domain.Exceptions;
using Microsoft.EntityFrameworkCore;

namespace MarketingKanban.Application.Users;

/// <summary>
/// Settings → Users → Erase personal data (business-rules#Erasing someone, #240), for someone who left and asked for it. The
/// account's row stays as "Deleted user", so what they made stays whole for the others; everything that says who it was goes.
/// Most places read the name from that row. This is about the rest: names and addresses kept as text. A new place that
/// keeps one belongs here too (UserErasureTests looks through every text column of the database).
/// </summary>
public sealed class UserErasureService(IAppDbContext db, IAccessService access, ICurrentUser currentUser, TimeProvider time,
    InviteService invites, TicketNotifier notifier, IDescriptionSanitizer sanitizer, BoardLog log, Realtime.IBoardEvents events)
{
    /// <summary>Ticket lines whose old, and whose new value is someone's name. For lines from before #240, which don't say whose.</summary>
    private static readonly TicketActivityType[] OldIsPerson =
        [TicketActivityType.AssigneeRemoved, TicketActivityType.CommentDeleted, TicketActivityType.ReporterChanged];
    private static readonly TicketActivityType[] NewIsPerson =
        [TicketActivityType.AssigneeAdded, TicketActivityType.CommentRestored, TicketActivityType.ReporterChanged];

    /// <summary>For good. One transaction: someone is erased everywhere or not at all.</summary>
    public async Task EraseAsync(Guid userId, CancellationToken ct)
    {
        await access.RequireAsync(Permission.WorkspaceManageUsers, ct);
        var address = await db.Users.Where(u => u.Id == userId && u.ErasedAt == null).Select(u => u.NormalizedEmail).SingleOrDefaultAsync(ct)
            ?? throw UserManagementService.UserNotFound();
        List<Guid> boards;
        await using (var tx = await db.Database.BeginTransactionAsync(ct))
        {
            // First the address, then the account: the order of inviting, which can be adding this person to a board right now.
            await invites.LockAddressAsync(address, ct);
            // The account is only held here, and changed once the boards are held too: a recurring ticket being created in
            // their name holds its board and waits for a changed account, which would be a deadlock.
            await db.Users.Where(u => u.Id == userId).ExecuteUpdateAsync(s => s.SetProperty(u => u.IsDisabled, u => u.IsDisabled), ct);
            var user = await db.Users.SingleOrDefaultAsync(u => u.Id == userId && u.ErasedAt == null, ct) ?? throw UserManagementService.UserNotFound();
            if (!user.IsDisabled)
                throw new ConflictException("USER_NOT_DISABLED", "Only someone who is disabled can be erased. Disable them first.");
            // Accepting an invite they sent writes their name on a board without that board's lock, only under this one.
            await invites.LockSentByAsync(userId, ct);
            // Every board (the lock of everything else that writes on one), so no line or comment with the name is added meanwhile.
            await db.Boards.ExecuteUpdateAsync(s => s.SetProperty(b => b.Name, b => b.Name), ct);
            boards = await db.Boards.Select(b => b.Id).ToListAsync(ct);

            var (name, email) = (user.DisplayName, user.Email);
            EraseAccount(user);
            await db.SaveChangesAsync(ct);
            await DeleteTheirsAsync(userId, address, email, ct);
            await RenameInInvitationsAsync(name, ct);
            await RenameInTicketHistoryAsync(user, name, ct);
            await RenameInBoardHistoryAsync(user, name, ct);
            await RenameMentionsAsync(userId, ct);
            await LeaveBoardsAsync(user, boards, ct);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        foreach (var boardId in boards) // the name is on open pages
            await events.BoardChangedAsync(boardId, CancellationToken.None);
    }

    private void EraseAccount(User user)
    {
        user.ErasedAt = time.GetUtcNow();
        user.DisplayName = User.ErasedName;
        user.UserName = user.NormalizedUserName = user.Email = user.NormalizedEmail = null; // free for a new invitation
        user.EmailConfirmed = false;
        user.PasswordHash = null;
        user.SecurityStamp = Guid.NewGuid().ToString("N");
        user.ConcurrencyStamp = Guid.NewGuid().ToString("N"); // a change to the account that was already under way is refused
        user.WorkspaceRole = WorkspaceRole.Member;
        user.HasAvatar = false;
        user.AvatarVersion++;
    }

    /// <summary>What is only about them.</summary>
    private async Task DeleteTheirsAsync(Guid userId, string address, string? email, CancellationToken ct)
    {
        await db.UserAvatars.Where(a => a.UserId == userId).ExecuteDeleteAsync(ct);
        await db.UserLogins.Where(l => l.UserId == userId).ExecuteDeleteAsync(ct);
        await db.UserSessions.Where(s => s.UserId == userId).ExecuteDeleteAsync(ct);
        await db.McpConnections.Where(c => c.UserId == userId).ExecuteDeleteAsync(ct); // with the record of what they did
        await db.EndCalendarFeedAsync(userId, ct);
        await db.PasswordResetTokens.Where(t => t.UserId == userId).ExecuteDeleteAsync(ct);
        await db.UserNotificationPreferences.Where(p => p.UserId == userId).ExecuteDeleteAsync(ct);
        await db.SavedFilters.Where(f => f.UserId == userId).ExecuteDeleteAsync(ct);
        await db.InboxItems.WithDeleted().Where(i => i.RecipientId == userId).ExecuteDeleteAsync(ct);
        await db.PendingNotifications.WithDeleted().Where(n => n.RecipientId == userId).ExecuteDeleteAsync(ct);
        await db.SentReminders.Where(r => r.UserId == userId).ExecuteDeleteAsync(ct);
        await db.Invites.Where(i => i.NormalizedEmail == address).ExecuteDeleteAsync(ct); // accepted ones too
        await db.EmailMessages.Where(m => m.To == email || m.To.ToUpper() == address).ExecuteDeleteAsync(ct);
    }

    /// <summary>
    /// Mail to others stays, but an invitation says who sent it: in its subject, and in its text until it went out (then the
    /// text is emptied). Mail doesn't keep whose name it is, so one from someone else with this name changes too.
    /// </summary>
    private async Task RenameInInvitationsAsync(string name, CancellationToken ct)
    {
        const string invites = " invited you to ";
        var (old, now) = (name + invites, User.ErasedName + invites);
        var oldHtml = WebUtility.HtmlEncode(name) + invites; // as EmailTemplate writes it
        await db.EmailMessages.Where(m => m.Subject.StartsWith(old)).ExecuteUpdateAsync(s => s
            .SetProperty(m => m.Subject, m => m.Subject.Replace(old, now))
            .SetProperty(m => m.TextBody, m => m.TextBody.Replace(old, now))
            .SetProperty(m => m.HtmlBody, m => m.HtmlBody.Replace(oldHtml, now)), ct);
    }

    /// <summary>
    /// Lines from before #240 don't always say whose name it is. Those with this name go too, from when the account was made:
    /// if someone else has the same one, that can be about them, but leaving it would leave the name of someone who asked to
    /// be erased.
    /// </summary>
    private async Task RenameInTicketHistoryAsync(User user, string name, CancellationToken ct)
    {
        var (userId, since) = (user.Id, user.CreatedAt);
        await db.TicketActivity
            .Where(a => a.OldPersonId == userId || (a.OldPersonId == null && a.CreatedAt >= since && OldIsPerson.Contains(a.Type) && a.OldValue == name))
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.OldValue, User.ErasedName), ct);
        await db.TicketActivity
            .Where(a => a.NewPersonId == userId || (a.NewPersonId == null && a.CreatedAt >= since && NewIsPerson.Contains(a.Type) && a.NewValue == name))
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.NewValue, User.ErasedName), ct);
    }

    private async Task RenameInBoardHistoryAsync(User user, string name, CancellationToken ct)
    {
        var (userId, since) = (user.Id, user.CreatedAt);
        await db.BoardActivity
            .Where(a => a.PersonId == userId || (a.PersonId == null && a.CreatedAt >= since && a.Subject == BoardSubject.Member && a.Name == name))
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.Name, User.ErasedName), ct);

        // Who invited them, who had deleted it, and the assignees of a recurring ticket: one name or more.
        var lines = await db.BoardActivity
            .Where(a => a.OldPeople.Contains(userId) || a.NewPeople.Contains(userId)
                || (a.CreatedAt >= since && (a.Action == BoardAction.Joined || a.Action == BoardAction.DeletedForGood || a.Detail == BoardDetail.Assignees)
                    && ((a.OldPeople.Count == 0 && a.OldValue!.Contains(name)) || (a.NewPeople.Count == 0 && a.NewValue!.Contains(name)))))
            .ToListAsync(ct);
        var ids = lines.SelectMany(a => a.OldPeople.Concat(a.NewPeople)).Distinct().ToList();
        var names = await db.Users.Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.DisplayName, ct);
        // Of a line from before #240 only the text is known: the name as one of a list, not as part of a longer one.
        var inList = new Regex($"(?<=^|, ){Regex.Escape(name)}(?=$|, )", RegexOptions.CultureInvariant);
        string? Renamed(string? value, List<Guid> people) =>
            people.Contains(userId) ? RecurringTaskService.Names(people, names) // the whole list again: they can have had another name then
            : people.Count == 0 && value is not null ? inList.Replace(value, User.ErasedName) : value;
        foreach (var line in lines)
        {
            line.OldValue = Renamed(line.OldValue, line.OldPeople);
            if (line.Action != BoardAction.Joined) // there the new value is a role
                line.NewValue = Renamed(line.NewValue, line.NewPeople);
        }
    }

    /// <summary>In deleted comments too, and in what quotes one: the bell, mail that still has to go out, the list of deleted things.</summary>
    private async Task RenameMentionsAsync(Guid userId, CancellationToken ct)
    {
        var id = userId.ToString();
        foreach (var comment in await db.Comments.WithDeleted().Where(c => c.Body.Contains(id)).ToListAsync(ct))
        {
            var body = sanitizer.RenameMention(comment.Body, userId, User.ErasedName);
            // The name can be longer than theirs, and the comment as long as it may be.
            comment.SetBody(body.Length <= Comment.MaxBodyLength ? body : sanitizer.RenameMention(comment.Body, userId, "?"), sanitizer);
            await notifier.UpdateCommentAsync(comment.Id, comment.Body, ct);
            var excerpt = TicketNotifier.Excerpt(comment.Body);
            await db.Deletions.Where(d => d.Kind == DeletedKind.Comment && d.ItemId == comment.Id).ExecuteUpdateAsync(s => s.SetProperty(d => d.Name, excerpt), ct);
        }
    }

    /// <summary>
    /// Off every board and its tickets, like someone who is taken off one: an assignee nobody knows can't do the work.
    /// They stay the reporter and creator of what they made.
    /// </summary>
    private async Task LeaveBoardsAsync(User user, List<Guid> boards, CancellationToken ct)
    {
        var (me, now) = (currentUser.UserId!.Value, time.GetUtcNow());
        var member = await db.BoardMembers.Where(m => m.UserId == user.Id).ToListAsync(ct);
        db.BoardMembers.RemoveRange(member);
        foreach (var m in member)
            log.Add(m.BoardId, BoardSubject.Member, BoardAction.Deleted, user.DisplayName, oldValue: m.Role.ToString(), personId: user.Id);
        var memberOf = member.ConvertAll(m => m.BoardId);
        await BoardLeaver.UnassignAsync(db, memberOf, user, me, now, logged: true, ct);
        await BoardLeaver.UnassignAsync(db, boards.Except(memberOf).ToList(), user, me, now, logged: false, ct); // as a Workspace Admin
    }
}
