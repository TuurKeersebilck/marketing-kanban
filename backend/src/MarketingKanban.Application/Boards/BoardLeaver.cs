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
    /// </summary>
    /// <returns>The boards where a ticket or a recurring ticket lost them, to tell people who have those open.</returns>
    public static async Task<IReadOnlyList<Guid>> UnassignAsync(IAppDbContext db, IReadOnlyCollection<Guid> boardIds, User user,
        Guid actorId, DateTimeOffset now, CancellationToken ct)
    {
        await db.TicketWatchers.Where(w => w.UserId == user.Id && boardIds.Contains(w.Ticket.BoardId)).ExecuteDeleteAsync(ct);

        var templates = await db.RecurringTasks.Where(r => boardIds.Contains(r.BoardId) && r.Assignees.Any(a => a.UserId == user.Id))
            .Select(r => new { r.Id, r.BoardId }).ToListAsync(ct);
        var templateIds = templates.Select(r => r.Id).ToList();
        await db.RecurringTaskAssignees.Where(a => a.UserId == user.Id && templateIds.Contains(a.RecurringTaskId)).ExecuteDeleteAsync(ct);

        var tickets = await db.TicketAssignees.Where(a => a.UserId == user.Id && boardIds.Contains(a.Ticket.BoardId))
            .Select(a => new { a.TicketId, a.Ticket.BoardId }).ToListAsync(ct);
        var ticketIds = tickets.Select(t => t.TicketId).ToList();
        await db.TicketAssignees.Where(a => a.UserId == user.Id && ticketIds.Contains(a.TicketId)).ExecuteDeleteAsync(ct);
        await db.Tickets.Where(t => ticketIds.Contains(t.Id)).ExecuteUpdateAsync(u => u.SetProperty(t => t.UpdatedAt, now), ct);
        foreach (var ticketId in ticketIds)
            db.TicketActivity.Add(new TicketActivity
            {
                Id = Guid.NewGuid(), TicketId = ticketId, ActorId = actorId,
                Type = TicketActivityType.AssigneeRemoved, OldValue = user.DisplayName, CreatedAt = now,
            });
        return tickets.Select(t => t.BoardId).Concat(templates.Select(r => r.BoardId)).Distinct().ToList();
    }
}
