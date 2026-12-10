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
/// starts by locking the board's column rows, so the "at least one Done" check and the neighbours a
/// new position is computed from can't change underneath it.
/// </summary>
public sealed class ColumnService(IAppDbContext db, IAccessService access, BoardService boards)
{
    public async Task<BoardDto> AddAsync(Guid boardId, string name, ColumnCategory category, CancellationToken ct)
    {
        await access.RequireAsync(Permission.BoardManage, boardId, ct);
        name = ValidName(name);
        EnsureSettable(category);

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LockColumnsAsync(boardId, ct);
        var last = await db.Columns.Where(c => c.BoardId == boardId)
            .OrderByDescending(c => c.Position).Select(c => c.Position).FirstOrDefaultAsync(ct);
        db.Columns.Add(new Column
        {
            Id = Guid.NewGuid(), BoardId = boardId, Name = name, Category = category,
            Position = FractionalIndex.Between(last, null),
        });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await boards.ReadAsync(boardId, ct);
    }

    /// <summary>Rename and set the category. The Backlog column can be renamed, never recategorised.</summary>
    public async Task<BoardDto> UpdateAsync(Guid boardId, Guid columnId, string name, ColumnCategory category, CancellationToken ct)
    {
        await access.RequireAsync(Permission.BoardManage, boardId, ct);
        name = ValidName(name);

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LockColumnsAsync(boardId, ct);
        var column = await FindAsync(boardId, columnId, ct);
        if (category != column.Category)
        {
            if (column.Category == ColumnCategory.Backlog)
                throw BacklogFixed();
            EnsureSettable(category);
            if (column.Category == ColumnCategory.Done)
                await EnsureAnotherDoneAsync(boardId, columnId, ct);
            // Tickets in this column: entering or leaving Done sets or clears CompletedAt (#15).
            column.Category = category;
        }
        column.Name = name;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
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
        await LockColumnsAsync(boardId, ct);
        var column = await FindAsync(boardId, columnId, ct);
        if (column.Category == ColumnCategory.Backlog)
            throw BacklogFixed();

        // The others in order; the moved column leaves its old spot.
        var others = await db.Columns.Where(c => c.BoardId == boardId && c.Id != columnId)
            .OrderBy(c => c.Position).Select(c => new { c.Id, c.Position, c.Category }).ToListAsync(ct);
        var anchor = afterId is null
            ? others.FindIndex(c => c.Category == ColumnCategory.Backlog)
            : others.FindIndex(c => c.Id == afterId);
        if (anchor < 0)
            throw new NotFoundException("COLUMN_NOT_FOUND", "Column not found.");

        var before = others[anchor].Position;
        var after = anchor + 1 < others.Count ? others[anchor + 1].Position : null;
        column.Position = FractionalIndex.Between(before, after);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await boards.ReadAsync(boardId, ct);
    }

    public async Task<BoardDto> DeleteAsync(Guid boardId, Guid columnId, CancellationToken ct)
    {
        await access.RequireAsync(Permission.BoardManage, boardId, ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LockColumnsAsync(boardId, ct);
        var column = await FindAsync(boardId, columnId, ct);
        if (column.Category == ColumnCategory.Backlog)
            throw BacklogFixed();
        if (column.Category == ColumnCategory.Done)
            await EnsureAnotherDoneAsync(boardId, columnId, ct);
        // A column that still has tickets, archived ones included, can't be deleted: 409
        // COLUMN_HAS_TICKETS. The check is added with tickets (#15), see technical-debt.md.
        db.Columns.Remove(column);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await boards.ReadAsync(boardId, ct);
    }

    /// <summary>A no-op update that takes row locks on every column of the board until the transaction ends.</summary>
    private Task LockColumnsAsync(Guid boardId, CancellationToken ct) =>
        db.Columns.Where(c => c.BoardId == boardId)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.Position, c => c.Position), ct);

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
