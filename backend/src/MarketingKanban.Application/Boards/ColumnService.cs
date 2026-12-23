using MarketingKanban.Application.Abstractions;
using MarketingKanban.Application.Authorization;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;
using MarketingKanban.Domain.Exceptions;
using MarketingKanban.Domain.Ordering;
using Microsoft.EntityFrameworkCore;

namespace MarketingKanban.Application.Boards;

/// <summary>
/// Board settings → Columns (business-rules#Columns). Every change returns the whole board, so the
/// page shows the columns in their new order. Changes to one board's columns run one at a time: each
/// starts by locking the board row, so the "at least one Done" check and the neighbours a new
/// position is computed from can't change underneath it.
/// </summary>
public sealed class ColumnService(IAppDbContext db, IAccessService access, BoardService boards, TimeProvider time, Activity.BoardLog log,
    Realtime.IBoardEvents events)
{
    /// <summary>A moved column's key longer than this triggers fresh keys for the whole board.</summary>
    public const int RebalanceLength = 50;

    public async Task<BoardDto> AddAsync(Guid boardId, string name, ColumnCategory category, CancellationToken ct)
    {
        await access.RequireAsync(Permission.BoardManage, boardId, ct);
        name = ValidName(name);
        EnsureSettable(category);

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.LockBoardAsync(boardId, ct);
        var last = await db.Columns.Where(c => c.BoardId == boardId)
            .OrderByDescending(c => c.Position).Select(c => c.Position).FirstOrDefaultAsync(ct);
        db.Columns.Add(new Column
        {
            Id = Guid.NewGuid(), BoardId = boardId, Name = name, Category = category,
            Position = FractionalIndex.Between(last, null),
        });
        log.Add(boardId, BoardSubject.Column, BoardAction.Added, name, newValue: category.ToString());
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        await events.BoardChangedAsync(boardId, ct);
        return await boards.ReadAsync(boardId, ct);
    }

    /// <summary>Rename and set the category. The Backlog column can be renamed, never recategorised.</summary>
    public async Task<BoardDto> UpdateAsync(Guid boardId, Guid columnId, string name, ColumnCategory category, CancellationToken ct)
    {
        await access.RequireAsync(Permission.BoardManage, boardId, ct);
        name = ValidName(name);

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.LockBoardAsync(boardId, ct);
        var column = await FindAsync(boardId, columnId, ct);
        log.Renamed(boardId, BoardSubject.Column, column.Name, name);
        log.Changed(boardId, BoardSubject.Column, name, BoardDetail.Category, column.Category.ToString(), category.ToString());
        if (category != column.Category)
        {
            if (column.Category == ColumnCategory.Backlog)
                throw BacklogFixed();
            EnsureSettable(category);
            if (column.Category == ColumnCategory.Done)
                await EnsureAnotherDoneAsync(boardId, columnId, ct);
            await FollowDoneAsync(columnId, column.Category, category, ct);
            column.Category = category;
        }
        column.Name = name;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        await events.BoardChangedAsync(boardId, ct);
        return await boards.ReadAsync(boardId, ct);
    }

    /// <summary>
    /// Puts the column right after <paramref name="afterId"/>, or first (right after the Backlog
    /// column, which stays first) when it is null. The server computes the position.
    /// </summary>
    public async Task<BoardDto> MoveAsync(Guid boardId, Guid columnId, Guid? afterId, CancellationToken ct)
    {
        await access.RequireAsync(Permission.BoardManage, boardId, ct);
        if (afterId == columnId)
            throw new ValidationException("VALIDATION_FAILED", "A column can't be placed after itself.",
                new Dictionary<string, string[]> { ["afterId"] = ["Choose another column."] });

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.LockBoardAsync(boardId, ct);
        var column = await FindAsync(boardId, columnId, ct);
        if (column.Category == ColumnCategory.Backlog)
            throw BacklogFixed();

        // The others in order; the moved column leaves its old spot.
        var others = await db.Columns.Where(c => c.BoardId == boardId && c.Id != columnId)
            .OrderBy(c => c.Position).Select(c => new { c.Id, c.Name, c.Position, c.Category }).ToListAsync(ct);
        var anchor = afterId is null
            ? others.FindIndex(c => c.Category == ColumnCategory.Backlog)
            : others.FindIndex(c => c.Id == afterId);
        if (anchor < 0)
            throw new NotFoundException("COLUMN_NOT_FOUND", "Column not found.");

        // The Backlog column always comes first, so there is one before it.
        var old = others.FindLastIndex(c => string.CompareOrdinal(c.Position, column.Position) < 0);
        if (old != anchor)
            log.Add(boardId, BoardSubject.Column, BoardAction.Moved, column.Name, old < 0 ? null : others[old].Name, others[anchor].Name);

        var before = others[anchor].Position;
        var after = anchor + 1 < others.Count ? others[anchor + 1].Position : null;
        column.Position = FractionalIndex.Between(before, after);
        if (column.Position.Length > RebalanceLength)
        {
            // Hundreds of moves between the same neighbours grow keys towards the 100-character
            // limit: hand out fresh short keys to every column, in the new order.
            var order = others.Select(c => c.Id).ToList();
            order.Insert(anchor + 1, columnId);
            var all = await db.Columns.Where(c => c.BoardId == boardId).ToDictionaryAsync(c => c.Id, ct);
            string? previous = null;
            foreach (var id in order)
                previous = all[id].Position = FractionalIndex.Between(previous, null);
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        await events.BoardChangedAsync(boardId, ct);
        return await boards.ReadAsync(boardId, ct);
    }

    public async Task<BoardDto> DeleteAsync(Guid boardId, Guid columnId, CancellationToken ct)
    {
        await access.RequireAsync(Permission.BoardManage, boardId, ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.LockBoardAsync(boardId, ct);
        var column = await FindAsync(boardId, columnId, ct);
        if (column.Category == ColumnCategory.Backlog)
            throw BacklogFixed();
        if (column.Category == ColumnCategory.Done)
            await EnsureAnotherDoneAsync(boardId, columnId, ct);
        // Archived tickets count: they still belong to the column and are restored into it.
        if (await db.Tickets.AnyAsync(t => t.ColumnId == columnId, ct))
            throw new ConflictException("COLUMN_HAS_TICKETS", "This column still has tickets, archived ones included. Move them first.");
        if (await db.RecurringTasks.AnyAsync(r => r.ColumnId == columnId, ct))
            throw new ConflictException("COLUMN_HAS_RECURRING_TICKETS", "Recurring tickets create their tickets in this column. Change or delete them first.");
        // Deleted ones (#231) don't keep a column: put back, they go to the backlog.
        var backlogId = await db.Columns.Where(c => c.BoardId == boardId && c.Category == ColumnCategory.Backlog).Select(c => c.Id).SingleAsync(ct);
        await db.Tickets.OnlyDeleted().Where(t => t.ColumnId == columnId).ExecuteUpdateAsync(s => s.SetProperty(t => t.ColumnId, backlogId), ct);
        await db.RecurringTasks.OnlyDeleted().Where(r => r.ColumnId == columnId).ExecuteUpdateAsync(s => s.SetProperty(r => r.ColumnId, backlogId), ct);
        db.Columns.Remove(column);
        log.Add(boardId, BoardSubject.Column, BoardAction.Deleted, column.Name);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        await events.BoardChangedAsync(boardId, ct);
        return await boards.ReadAsync(boardId, ct);
    }

    /// <summary>
    /// A column becoming Done completes its tickets (now); one that stops being Done un-completes them.
    /// Already-completed tickets keep their time when a Done column stays Done.
    /// </summary>
    private async Task FollowDoneAsync(Guid columnId, ColumnCategory from, ColumnCategory to, CancellationToken ct)
    {
        if (from != ColumnCategory.Done && to == ColumnCategory.Done)
        {
            var now = time.GetUtcNow();
            await db.Tickets.Where(t => t.ColumnId == columnId && t.CompletedAt == null)
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.CompletedAt, now).SetProperty(t => t.UpdatedAt, now), ct);
        }
        else if (from == ColumnCategory.Done && to != ColumnCategory.Done)
        {
            var now = time.GetUtcNow();
            await db.Tickets.Where(t => t.ColumnId == columnId)
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.CompletedAt, (DateTimeOffset?)null).SetProperty(t => t.UpdatedAt, now), ct);
        }
    }

    private async Task<Column> FindAsync(Guid boardId, Guid columnId, CancellationToken ct) =>
        await db.Columns.SingleOrDefaultAsync(c => c.Id == columnId && c.BoardId == boardId, ct)
        ?? throw new NotFoundException("COLUMN_NOT_FOUND", "Column not found.");

    private async Task EnsureAnotherDoneAsync(Guid boardId, Guid columnId, CancellationToken ct)
    {
        if (!await db.Columns.AnyAsync(c => c.BoardId == boardId && c.Id != columnId && c.Category == ColumnCategory.Done, ct))
            throw new ConflictException("LAST_DONE_COLUMN", "A board needs at least one Done column.");
    }

    private static string ValidName(string name)
    {
        name = name.Trim();
        if (name.Length is 0 or > Column.MaxNameLength)
            throw new ValidationException("VALIDATION_FAILED", "Some fields are invalid.",
                new Dictionary<string, string[]> { ["name"] = [$"Use 1 to {Column.MaxNameLength} characters."] });
        return name;
    }

    /// <summary>Backlog is fixed (one per board, made with the board); undefined numbers are refused.</summary>
    private static void EnsureSettable(ColumnCategory category)
    {
        if (category == ColumnCategory.Backlog || !Enum.IsDefined(category))
            throw new ValidationException("VALIDATION_FAILED", "Some fields are invalid.",
                new Dictionary<string, string[]> { ["category"] = ["Choose To do, In progress or Done."] });
    }

    private static ConflictException BacklogFixed() =>
        new("BACKLOG_COLUMN_FIXED", "The Backlog column always stays first and can't be deleted or given another category.");
}
