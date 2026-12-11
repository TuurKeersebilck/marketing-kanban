using MarketingKanban.Application.Abstractions;
using MarketingKanban.Application.Authorization;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;
using MarketingKanban.Domain.Exceptions;
using MarketingKanban.Domain.Ordering;
using Microsoft.EntityFrameworkCore;

namespace MarketingKanban.Application.Tickets;

public sealed record UserRefDto(Guid Id, string DisplayName);

public sealed record TicketDto(
    Guid Id,
    Guid BoardId,
    Guid ColumnId,
    int Number,
    string Key,
    string Title,
    DateOnly? DueDate,
    TicketPriority? Priority,
    string Position,
    bool IsArchived,
    DateTimeOffset? CompletedAt,
    UserRefDto CreatedBy,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    uint Version);

public sealed record TicketActivityDto(
    Guid Id,
    TicketActivityType Type,
    UserRefDto Actor,
    string? OldValue,
    string? NewValue,
    DateTimeOffset CreatedAt);

/// <summary>
/// Tickets (business-rules#Tickets). Every query is scoped to the board in the URL, after the
/// permission check on that board: a ticket of another board is 404 <c>TICKET_NOT_FOUND</c>. Every
/// change writes its activity in the same SaveChanges (one transaction).
/// </summary>
public sealed class TicketService(IAppDbContext db, IAccessService access, ICurrentUser currentUser, TimeProvider time)
{
    /// <summary>
    /// The board's tickets: active ones in board order (column, then position), or the archived ones,
    /// most recently changed first.
    /// </summary>
    public async Task<IReadOnlyList<TicketDto>> ListAsync(Guid boardId, bool archived, CancellationToken ct)
    {
        await access.RequireAsync(Permission.BoardView, boardId, ct);
        var tickets = db.Tickets.AsNoTracking().Where(t => t.BoardId == boardId && t.IsArchived == archived);
        tickets = archived
            ? tickets.OrderByDescending(t => t.UpdatedAt).ThenByDescending(t => t.Number)
            : tickets.OrderBy(t => t.Column.Position).ThenBy(t => t.Position).ThenBy(t => t.Number);
        return await Project(tickets).ToListAsync(ct);
    }

    public async Task<TicketDto> GetAsync(Guid boardId, Guid ticketId, CancellationToken ct)
    {
        await access.RequireAsync(Permission.BoardView, boardId, ct);
        return await ReadAsync(boardId, ticketId, ct);
    }

    /// <summary>By its number on the board: what a link like /b/MKT/MKT-012 carries. Archived tickets too.</summary>
    public async Task<TicketDto> GetByNumberAsync(Guid boardId, int number, CancellationToken ct)
    {
        await access.RequireAsync(Permission.BoardView, boardId, ct);
        return await Project(db.Tickets.AsNoTracking().Where(t => t.BoardId == boardId && t.Number == number))
            .SingleOrDefaultAsync(ct) ?? throw NotFound();
    }

    /// <summary>Newest first; rows of one edit in the order they were written (title, due date, priority).</summary>
    public async Task<IReadOnlyList<TicketActivityDto>> ActivityAsync(Guid boardId, Guid ticketId, CancellationToken ct)
    {
        await access.RequireAsync(Permission.BoardView, boardId, ct);
        if (!await db.Tickets.AnyAsync(t => t.Id == ticketId && t.BoardId == boardId, ct))
            throw NotFound();
        return await db.TicketActivity.AsNoTracking().Where(a => a.TicketId == ticketId)
            .OrderByDescending(a => a.CreatedAt).ThenByDescending(a => a.Step)
            .Select(a => new TicketActivityDto(a.Id, a.Type, new UserRefDto(a.ActorId, a.Actor.DisplayName),
                a.OldValue, a.NewValue, a.CreatedAt))
            .ToListAsync(ct);
    }

    /// <summary>
    /// Creates the ticket at the bottom of <paramref name="columnId"/>. The number comes from the
    /// board's counter: the increment locks the board row until commit, so parallel creates take
    /// turns and each reads back its own value. A failed create rolls the increment back with it,
    /// so numbers have no gaps.
    /// </summary>
    public async Task<TicketDto> CreateAsync(Guid boardId, Guid columnId, string title, DateOnly? dueDate,
        TicketPriority? priority, CancellationToken ct)
    {
        await access.RequireAsync(Permission.TicketCreate, boardId, ct);
        title = ValidTitle(title);
        EnsureDefined(priority);
        var now = time.GetUtcNow();

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Boards.Where(b => b.Id == boardId)
            .ExecuteUpdateAsync(s => s.SetProperty(b => b.TicketCounter, b => b.TicketCounter + 1), ct);
        var number = await db.Boards.Where(b => b.Id == boardId).Select(b => b.TicketCounter).SingleAsync(ct);

        // Checked under the board lock, which column changes take too: the column can't be deleted
        // or recategorised between this check and the insert.
        var category = await db.Columns.Where(c => c.Id == columnId && c.BoardId == boardId)
            .Select(c => (ColumnCategory?)c.Category).SingleOrDefaultAsync(ct)
            ?? throw new NotFoundException("COLUMN_NOT_FOUND", "Column not found.");

        var ticket = new Ticket
        {
            Id = Guid.NewGuid(), BoardId = boardId, ColumnId = columnId, Number = number, Title = title,
            DueDate = dueDate, Priority = priority, Position = await BottomOfAsync(columnId, null, ct),
            CompletedAt = category == ColumnCategory.Done ? now : null,
            CreatedById = currentUser.UserId!.Value, CreatedAt = now, UpdatedAt = now,
        };
        db.Tickets.Add(ticket);
        Log(ticket.Id, TicketActivityType.Created, null, title, now);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await ReadAsync(boardId, ticket.Id, ct);
    }

    /// <summary>
    /// Sets title, due date and priority. <paramref name="version"/> is the one the caller last read:
    /// if the ticket changed since, 409 <c>TICKET_CHANGED</c> and nothing is saved.
    /// </summary>
    public async Task<TicketDto> UpdateAsync(Guid boardId, Guid ticketId, string title, DateOnly? dueDate,
        TicketPriority? priority, uint version, CancellationToken ct)
    {
        await access.RequireAsync(Permission.TicketEdit, boardId, ct);
        title = ValidTitle(title);
        EnsureDefined(priority);

        var ticket = await FindAsync(boardId, ticketId, ct);
        if (ticket.IsArchived)
            throw new ConflictException("TICKET_ARCHIVED", "Archived tickets are read-only. Restore it to edit it.");
        // Stale before we read it: refuse. A write between our read and our save is caught by EF,
        // whose UPDATE carries "WHERE xmin = <the version we read>" (DbUpdateConcurrencyException below).
        if (ticket.Version != version)
            throw Changed();

        var now = time.GetUtcNow();
        if (ticket.Title != title)
            Log(ticket.Id, TicketActivityType.TitleChanged, ticket.Title, ticket.Title = title, now);
        if (ticket.DueDate != dueDate)
            Log(ticket.Id, TicketActivityType.DueDateChanged, Text(ticket.DueDate), Text(ticket.DueDate = dueDate), now);
        if (ticket.Priority != priority)
            Log(ticket.Id, TicketActivityType.PriorityChanged, ticket.Priority?.ToString(), (ticket.Priority = priority)?.ToString(), now);

        if (db.Entry(ticket).State == EntityState.Modified)
        {
            ticket.UpdatedAt = now;
            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException e)
            {
                // Deleted meanwhile: the UPDATE found nothing, or the activity rows lost their ticket (FK).
                if (!await db.Tickets.AnyAsync(t => t.Id == ticketId, CancellationToken.None))
                    throw NotFound();
                if (e is DbUpdateConcurrencyException)
                    throw Changed();
                throw;
            }
        }
        return await ReadAsync(boardId, ticketId, ct);
    }

    /// <summary>
    /// Archive hides the ticket from the board and backlog; restore puts it back at the bottom of its
    /// column. Doing what is already done is a no-op. Not a content edit, so no version check: one
    /// statement without the xmin condition, so an edit saved at the same moment doesn't make it fail.
    /// The state is re-checked in the statement, so two archives at once log one Archived.
    /// </summary>
    public async Task<TicketDto> SetArchivedAsync(Guid boardId, Guid ticketId, bool archived, CancellationToken ct)
    {
        await access.RequireAsync(Permission.TicketEdit, boardId, ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (!archived)
            await LockBoardAsync(boardId, ct); // the bottom of the column can't move while we compute it
        var ticket = await db.Tickets.AsNoTracking().Where(t => t.Id == ticketId && t.BoardId == boardId)
            .Select(t => new { t.ColumnId, t.IsArchived, t.Position }).SingleOrDefaultAsync(ct) ?? throw NotFound();
        if (ticket.IsArchived != archived)
        {
            var now = time.GetUtcNow();
            var position = archived ? ticket.Position : await BottomOfAsync(ticket.ColumnId, ticketId, ct);
            var changed = await db.Tickets.Where(t => t.Id == ticketId && t.IsArchived != archived)
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.IsArchived, archived)
                    .SetProperty(t => t.Position, position).SetProperty(t => t.UpdatedAt, now), ct);
            if (changed == 1)
            {
                Log(ticketId, archived ? TicketActivityType.Archived : TicketActivityType.Restored, null, null, now);
                await db.SaveChangesAsync(ct);
            }
        }
        await tx.CommitAsync(ct);
        return await ReadAsync(boardId, ticketId, ct);
    }

    /// <summary>A moved ticket's key longer than this hands every ticket in its column a fresh short key, in order.</summary>
    public const int RebalanceLength = 50;

    /// <summary>
    /// Puts the ticket in <paramref name="columnId"/> between two neighbours the client saw:
    /// <paramref name="beforeId"/> is the ticket that ends up directly above it, <paramref name="afterId"/>
    /// the one directly below; only afterId means the top, both null an empty column (it goes to the bottom). The server
    /// anchors on the first neighbour still in that column and reads the other side itself, so a client
    /// whose view is out of date can't break the order. Not a content edit: no version, last move wins.
    /// Entering a Done column completes the ticket, leaving one reopens it.
    /// </summary>
    public async Task<TicketDto> MoveAsync(Guid boardId, Guid ticketId, Guid columnId, Guid? beforeId, Guid? afterId,
        CancellationToken ct)
    {
        await access.RequireAsync(Permission.TicketEdit, boardId, ct);
        if (beforeId == ticketId || afterId == ticketId)
            throw new ValidationException("VALIDATION_FAILED", "A ticket can't be placed next to itself.");

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LockBoardAsync(boardId, ct); // positions in the column can't change while we compute one
        var ticket = await db.Tickets.AsNoTracking().Where(t => t.Id == ticketId && t.BoardId == boardId)
            .Select(t => new { t.ColumnId, t.IsArchived }).SingleOrDefaultAsync(ct) ?? throw NotFound();
        if (ticket.IsArchived)
            throw new ConflictException("TICKET_ARCHIVED", "Archived tickets are read-only. Restore it to move it.");
        var columns = await db.Columns.Where(c => c.BoardId == boardId)
            .Select(c => new { c.Id, c.Name, c.Category }).ToListAsync(ct);
        var from = columns.Single(c => c.Id == ticket.ColumnId);
        var to = columns.SingleOrDefault(c => c.Id == columnId)
            ?? throw new NotFoundException("COLUMN_NOT_FOUND", "Column not found.");

        // The column without the moved ticket, in order (archived tickets keep their spots).
        var others = await db.Tickets.Where(t => t.ColumnId == columnId && t.Id != ticketId)
            .OrderBy(t => t.Position).ThenBy(t => t.Number).Select(t => new { t.Id, t.Position }).ToListAsync(ct);
        var above = beforeId is null ? -1 : others.FindIndex(t => t.Id == beforeId);
        var below = afterId is null ? -1 : others.FindIndex(t => t.Id == afterId);
        // Index in `others` to insert at. No ticket above (beforeId null) is a drop at the top, also when
        // the ticket below has left meanwhile; a ticket above that isn't here any more falls back to the bottom.
        var slot = above >= 0 ? above + 1
            : below >= 0 ? below
            : beforeId is null && afterId is not null ? 0
            : others.Count;
        var position = FractionalIndex.Between(
            slot > 0 ? others[slot - 1].Position : null,
            slot < others.Count ? others[slot].Position : null);

        // Statements without the xmin condition (like archive): a move isn't a content edit, so an edit
        // saved at the same moment must not make it fail.
        if (position.Length > RebalanceLength)
        {
            var order = others.Select(t => t.Id).ToList();
            order.Insert(slot, ticketId);
            string? previous = null;
            foreach (var id in order)
            {
                var key = previous = FractionalIndex.Between(previous, null);
                if (id == ticketId)
                    position = key;
                else
                    await db.Tickets.Where(t => t.Id == id).ExecuteUpdateAsync(u => u.SetProperty(t => t.Position, key), ct);
            }
        }

        var now = time.GetUtcNow();
        var moved = from.Id == to.Id
            ? await db.Tickets.Where(t => t.Id == ticketId)
                .ExecuteUpdateAsync(u => u.SetProperty(t => t.Position, position), ct)
            : to.Category != ColumnCategory.Done
                ? await db.Tickets.Where(t => t.Id == ticketId).ExecuteUpdateAsync(u => u
                    .SetProperty(t => t.ColumnId, to.Id).SetProperty(t => t.Position, position)
                    .SetProperty(t => t.CompletedAt, (DateTimeOffset?)null).SetProperty(t => t.UpdatedAt, now), ct)
                : await db.Tickets.Where(t => t.Id == ticketId).ExecuteUpdateAsync(u => u
                    .SetProperty(t => t.ColumnId, to.Id).SetProperty(t => t.Position, position)
                    // Done to Done keeps the original completion time.
                    .SetProperty(t => t.CompletedAt, t => from.Category == ColumnCategory.Done ? t.CompletedAt : now)
                    .SetProperty(t => t.UpdatedAt, now), ct);
        if (moved == 0)
            throw NotFound(); // deleted meanwhile

        if (from.Id != to.Id)
        {
            Log(ticketId, TicketActivityType.StatusChanged, from.Name, to.Name, now);
            await db.SaveChangesAsync(ct);
        }
        await tx.CommitAsync(ct);
        return await ReadAsync(boardId, ticketId, ct);
    }

    /// <summary>
    /// "Move to board" from the Backlog tab: the bottom of the board's first Unstarted column, or of its
    /// first column outside the backlog when it has no Unstarted one (every board keeps a Done column).
    /// Only for a ticket still in the backlog, so a stale backlog page can't pull a ticket someone
    /// already moved on.
    /// </summary>
    public async Task<TicketDto> MoveToBoardAsync(Guid boardId, Guid ticketId, CancellationToken ct)
    {
        await access.RequireAsync(Permission.TicketEdit, boardId, ct);
        var columns = await db.Columns.Where(c => c.BoardId == boardId).OrderBy(c => c.Position)
            .Select(c => new { c.Id, c.Category }).ToListAsync(ct);
        var current = await db.Tickets.AsNoTracking().Where(t => t.Id == ticketId && t.BoardId == boardId)
            .Select(t => (Guid?)t.ColumnId).SingleOrDefaultAsync(ct) ?? throw NotFound();
        if (columns.Single(c => c.Id == current).Category != ColumnCategory.Backlog)
            throw new ConflictException("TICKET_NOT_IN_BACKLOG", "This ticket is already on the board.");
        var target = columns.FirstOrDefault(c => c.Category == ColumnCategory.Unstarted)
            ?? columns.First(c => c.Category != ColumnCategory.Backlog);
        // MoveAsync re-reads the ticket under the board lock; a ticket moved out of the backlog in
        // between still lands on the board, which is what was asked.
        return await MoveAsync(boardId, ticketId, target.Id, null, null, ct);
    }

    /// <summary>
    /// Permanent. Its activity goes with it (cascade). The number is not reused: the board counter
    /// never goes down. Comments, attachments (with their files) and assignments are removed here
    /// too once they exist (#19, #22).
    /// </summary>
    public async Task DeleteAsync(Guid boardId, Guid ticketId, CancellationToken ct)
    {
        await access.RequireAsync(Permission.TicketDelete, boardId, ct);
        // One statement without the xmin condition: an edit saved at the same moment can't make it fail,
        // and of two deletes at once the second finds nothing (404). Activity goes by the FK cascade.
        if (await db.Tickets.Where(t => t.Id == ticketId && t.BoardId == boardId).ExecuteDeleteAsync(ct) == 0)
            throw NotFound();
    }

    private IQueryable<TicketDto> Project(IQueryable<Ticket> tickets) =>
        tickets.Select(t => new TicketDto(
            t.Id, t.BoardId, t.ColumnId, t.Number, Ticket.FormatKey(t.Board.Prefix, t.Number), t.Title,
            t.DueDate, t.Priority, t.Position, t.IsArchived, t.CompletedAt,
            new UserRefDto(t.CreatedById, t.CreatedBy.DisplayName), t.CreatedAt, t.UpdatedAt, t.Version));

    private async Task<TicketDto> ReadAsync(Guid boardId, Guid ticketId, CancellationToken ct) =>
        await Project(db.Tickets.AsNoTracking().Where(t => t.Id == ticketId && t.BoardId == boardId))
            .SingleOrDefaultAsync(ct) ?? throw NotFound();

    private async Task<Ticket> FindAsync(Guid boardId, Guid ticketId, CancellationToken ct) =>
        await db.Tickets.SingleOrDefaultAsync(t => t.Id == ticketId && t.BoardId == boardId, ct) ?? throw NotFound();

    /// <summary>A position after every ticket in the column, archived ones included, so a restore keeps a free spot.</summary>
    private async Task<string> BottomOfAsync(Guid columnId, Guid? except, CancellationToken ct)
    {
        var last = await db.Tickets.Where(t => t.ColumnId == columnId && t.Id != except)
            .OrderByDescending(t => t.Position).Select(t => t.Position).FirstOrDefaultAsync(ct);
        return FractionalIndex.Between(last, null);
    }

    /// <summary>Same lock as column changes and ticket creates: a no-op update of the board row.</summary>
    private Task LockBoardAsync(Guid boardId, CancellationToken ct) =>
        db.Boards.Where(b => b.Id == boardId).ExecuteUpdateAsync(s => s.SetProperty(b => b.Name, b => b.Name), ct);

    /// <summary>Numbers the rows of one change: EF doesn't insert them in the order they were added.</summary>
    private int _step;

    private void Log(Guid ticketId, TicketActivityType type, string? oldValue, string? newValue, DateTimeOffset now) =>
        db.TicketActivity.Add(new TicketActivity
        {
            Id = Guid.NewGuid(), Step = _step++, TicketId = ticketId, ActorId = currentUser.UserId!.Value, Type = type,
            OldValue = oldValue, NewValue = newValue, CreatedAt = now,
        });

    private static string? Text(DateOnly? date) => date?.ToString("yyyy-MM-dd");

    private static string ValidTitle(string title)
    {
        title = title.Trim();
        if (title.Length is 0 or > Ticket.MaxTitleLength)
            throw new ValidationException("VALIDATION_FAILED", "Some fields are invalid.",
                new Dictionary<string, string[]> { ["title"] = [$"Use 1 to {Ticket.MaxTitleLength} characters."] });
        return title;
    }

    private static void EnsureDefined(TicketPriority? priority)
    {
        if (priority is { } p && !Enum.IsDefined(p))
            throw new ValidationException("VALIDATION_FAILED", "Some fields are invalid.",
                new Dictionary<string, string[]> { ["priority"] = ["Choose Low, Medium, High or Urgent, or none."] });
    }

    private static NotFoundException NotFound() => new("TICKET_NOT_FOUND", "Ticket not found.");

    private static ConflictException Changed() =>
        new("TICKET_CHANGED", "Someone else changed this ticket. Reload it to see their changes.");
}
