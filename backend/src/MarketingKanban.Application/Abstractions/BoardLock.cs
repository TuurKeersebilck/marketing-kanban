using Microsoft.EntityFrameworkCore;

namespace MarketingKanban.Application.Abstractions;

public static class BoardLock
{
    /// <summary>
    /// Until the caller's transaction ends, nobody else changes this board's structure or deletes something on it: a no-op
    /// update of the board row, the same lock TicketService, LabelService and the others take. Take it before reading what
    /// must still be there when you save: a deleted thing keeps its row (#231), so no foreign key catches it. One row, so two
    /// requests can't lock in different orders and deadlock (locking every column or ticket could).
    /// </summary>
    public static Task LockBoardAsync(this IAppDbContext db, Guid boardId, CancellationToken ct) =>
        db.Boards.Where(b => b.Id == boardId).ExecuteUpdateAsync(s => s.SetProperty(b => b.Name, b => b.Name), ct);
}
