using MarketingKanban.Application.Abstractions;
using MarketingKanban.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace MarketingKanban.Application.Tickets;

/// <summary>What My tasks shows (business-rules#My tasks): one rule for the page and the calendar feed.</summary>
public static class MyTasks
{
    /// <summary>Active tickets assigned to the user, not in a Done column, on those of these boards that aren't archived.</summary>
    /// <param name="visible">The boards this user can see.</param>
    public static IQueryable<Ticket> Of(IAppDbContext db, IQueryable<Board> visible, Guid userId) =>
        db.Tickets.AsNoTracking()
            .Where(t => !t.IsArchived && t.Column.Category != ColumnCategory.Done
                        && visible.Any(b => b.Id == t.BoardId && !b.IsArchived)
                        && db.TicketAssignees.Any(a => a.TicketId == t.Id && a.UserId == userId));
}
