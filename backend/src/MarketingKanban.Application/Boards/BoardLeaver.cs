using MarketingKanban.Application.Abstractions;
using MarketingKanban.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace MarketingKanban.Application.Boards;

/// <summary>What happens on a board's tickets when someone can't see that board anymore: taken off it, or no Workspace Admin anymore.</summary>
internal static class BoardLeaver
{
    /// <summary>
    /// They stop being an assignee there, logged on each ticket: tickets mustn't show assignees who can't see them.
    /// They stop watching its tickets too (not logged: watching is personal, not a change to the ticket), and leave its
    /// recurring templates' assignees (#30). In the caller's transaction, which holds the lock of these boards, like
    /// assigning does: an assign at the same moment either commits first (and is removed here) or sees they are gone.
    /// On deleted tickets too (#231), or they would be back on one that is restored.
    /// </summary>
    public static async Task UnassignAsync(IAppDbContext db, IReadOnlyCollection<Guid> boardIds, User user,
        Guid actorId, DateTimeOffset now, CancellationToken ct)
    {
        await db.TicketWatchers.WithDeleted().Where(w => w.UserId == user.Id && boardIds.Contains(w.Ticket.BoardId)).ExecuteDeleteAsync(ct);

        await db.RecurringTaskAssignees.WithDeleted()
            .Where(a => a.UserId == user.Id && db.RecurringTasks.Any(r => r.Id == a.RecurringTaskId && boardIds.Contains(r.BoardId)))
            .ExecuteDeleteAsync(ct);

        var ticketIds = await db.TicketAssignees.WithDeleted().Where(a => a.UserId == user.Id && boardIds.Contains(a.Ticket.BoardId))
            .Select(a => a.TicketId).ToListAsync(ct);
        await db.TicketAssignees.Where(a => a.UserId == user.Id && ticketIds.Contains(a.TicketId)).ExecuteDeleteAsync(ct);
        await db.Tickets.Where(t => ticketIds.Contains(t.Id)).ExecuteUpdateAsync(u => u.SetProperty(t => t.UpdatedAt, now), ct);
        foreach (var ticketId in ticketIds)
            db.TicketActivity.Add(new TicketActivity
            {
                Id = Guid.NewGuid(), TicketId = ticketId, ActorId = actorId,
                Type = TicketActivityType.AssigneeRemoved, OldValue = user.DisplayName, CreatedAt = now,
            });
    }
}
