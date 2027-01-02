using MarketingKanban.Application.Abstractions;
using MarketingKanban.Application.Authorization;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;
using MarketingKanban.Domain.Exceptions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace MarketingKanban.Application.Boards;

/// <summary>For the sidebar: every board the caller can see, archived ones flagged.</summary>
public sealed record BoardSummaryDto(Guid Id, string Name, string Prefix, bool IsArchived);

/// <summary>
/// For Home (#86): one live board with what is on it. Open is the columns the board shows before Done
/// (categories Unstarted and Started); Mine and Overdue count only those too, so they match the board
/// filters Home links to (the board view leaves the Backlog out).
/// </summary>
public sealed record BoardOverviewDto(Guid Id, string Name, string Prefix, int Backlog, int Open, int Done, int Mine, int Overdue);

public sealed record ColumnDto(Guid Id, string Name, ColumnCategory Category, string Position);

/// <summary>One board with its columns (in order) and what the caller may do on it, for showing actions.</summary>
public sealed record BoardDto(
    Guid Id,
    string Name,
    string? Subtitle,
    string Prefix,
    bool IsArchived,
    bool PrefixLocked,
    IReadOnlyList<ColumnDto> Columns,
    IReadOnlyList<Permission> Permissions,
    /// <summary>The ticket panel's properties in this board's order, hidden ones included (#196).</summary>
    IReadOnlyList<BoardFieldDto> Fields);

public sealed class BoardService(IAppDbContext db, IAccessService access, ICurrentUser currentUser, TimeProvider time,
    Activity.BoardLog log, Realtime.IBoardEvents events, Workspaces.WorkspaceClock clock, IAttachmentStorage storage, ILogger<BoardService> logger)
{
    public async Task<IReadOnlyList<BoardSummaryDto>> ListAsync(CancellationToken ct)
    {
        var boards = await access.VisibleBoardsAsync(ct);
        return await boards.AsNoTracking()
            .OrderBy(b => b.Name).ThenBy(b => b.Prefix)
            .Select(b => new BoardSummaryDto(b.Id, b.Name, b.Prefix, b.IsArchived))
            .ToListAsync(ct);
    }

    /// <summary>Home: the caller's live boards with ticket counts, archived boards and tickets left out.</summary>
    public async Task<IReadOnlyList<BoardOverviewDto>> OverviewAsync(CancellationToken ct)
    {
        var me = currentUser.UserId!.Value;
        var today = await clock.TodayAsync(ct);
        var boards = (await access.VisibleBoardsAsync(ct)).Where(b => !b.IsArchived);
        var live = db.Tickets.Where(t => !t.IsArchived);
        var open = live.Where(t => t.Column.Category == ColumnCategory.Unstarted || t.Column.Category == ColumnCategory.Started);
        return await boards.AsNoTracking()
            .OrderBy(b => b.Name).ThenBy(b => b.Prefix)
            .Select(b => new BoardOverviewDto(b.Id, b.Name, b.Prefix,
                live.Count(t => t.BoardId == b.Id && t.Column.Category == ColumnCategory.Backlog),
                open.Count(t => t.BoardId == b.Id),
                live.Count(t => t.BoardId == b.Id && t.Column.Category == ColumnCategory.Done),
                open.Count(t => t.BoardId == b.Id && t.Assignees.Any(a => a.UserId == me)),
                open.Count(t => t.BoardId == b.Id && t.DueDate < today)))
            .ToListAsync(ct);
    }

    public async Task<BoardDto> GetAsync(Guid boardId, CancellationToken ct)
    {
        await access.RequireAsync(Permission.BoardView, boardId, ct);
        return await ReadAsync(boardId, ct);
    }

    /// <summary>The board starts with the default columns, and its creator as Board Admin.</summary>
    public async Task<BoardDto> CreateAsync(string name, string prefix, CancellationToken ct)
    {
        await access.RequireAsync(Permission.BoardCreate, ct);
        var board = await NewAsync(name, prefix, ct);
        foreach (var (columnName, category, position) in Column.Defaults)
            board.Columns.Add(new Column { Id = Guid.NewGuid(), Name = columnName, Category = category, Position = position });
        log.Add(board.Id, BoardSubject.Board, BoardAction.Added, board.Name);

        await SaveNewAsync(board, ct);
        return await ReadAsync(board.Id, ct);
    }

    /// <summary>A board without columns yet, with the caller as Board Admin. Nothing is saved, and the caller has checked the permission.</summary>
    internal async Task<Board> NewAsync(string name, string prefix, CancellationToken ct)
    {
        (name, prefix, _) = Validate(name, prefix);
        await EnsurePrefixFreeAsync(prefix, null, ct);

        var now = time.GetUtcNow();
        var board = new Board { Id = Guid.NewGuid(), Name = name, Prefix = prefix, CreatedAt = now };
        // A member row even for Workspace Admins (who don't need one): the creator works on the board,
        // shows up as a member, and keeps Board Admin rights if their workspace role changes later.
        board.Members.Add(new BoardMember { UserId = currentUser.UserId!.Value, Role = BoardRole.Admin, AddedAt = now });
        db.Boards.Add(board);
        return board;
    }

    /// <summary>Saves a new board with everything that was added to it: all of it, or nothing.</summary>
    internal Task SaveNewAsync(Board board, CancellationToken ct) => PrefixRaceAsync(board.Prefix, () => db.SaveChangesAsync(ct));

    /// <summary>
    /// Rename, and (Workspace Admins) change the prefix while no ticket key with it exists yet. Without
    /// BoardChangePrefix the sent prefix is ignored and the stored one kept: such callers can't edit it in the
    /// UI, so a different value is a stale page (a Workspace Admin changed it meanwhile), and their rename
    /// must still save. It also means they never get an answer that depends on other boards' prefixes.
    /// </summary>
    /// <param name="newName">Null: as it is, and so for the other two (#291).</param>
    /// <param name="subtitle">Empty: none.</param>
    public async Task<BoardDto> UpdateAsync(Guid boardId, string? newName, string? newPrefix, string? subtitle, CancellationToken ct)
    {
        await access.RequireAsync(Permission.BoardManage, boardId, ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.LockBoardAsync(boardId, ct); // creating a ticket takes it too, so the prefix can't get used meanwhile
        var board = await db.Boards.SingleAsync(b => b.Id == boardId, ct);
        (var name, var prefix, subtitle) = Validate(newName ?? board.Name, newPrefix ?? board.Prefix, subtitle);

        if (prefix != board.Prefix && !await access.HasAsync(Permission.BoardChangePrefix, boardId, ct))
            prefix = board.Prefix;
        if (prefix != board.Prefix)
        {
            if (board.TicketCounter > 0)
                throw PrefixLocked();
            await EnsurePrefixFreeAsync(prefix, boardId, ct);
        }
        log.Renamed(boardId, BoardSubject.Board, board.Name, name);
        log.Changed(boardId, BoardSubject.Board, name, BoardDetail.Prefix, board.Prefix, prefix);
        (board.Name, board.Prefix) = (name, prefix);
        if (subtitle is not null)
        {
            var newSubtitle = subtitle.Length == 0 ? null : subtitle;
            log.Changed(boardId, BoardSubject.Board, name, BoardDetail.Subtitle, board.Subtitle, newSubtitle);
            board.Subtitle = newSubtitle;
        }
        await PrefixRaceAsync(prefix, () => db.SaveChangesAsync(ct));
        await tx.CommitAsync(ct);

        await events.BoardChangedAsync(boardId, ct); // a new prefix changes every key
        return await ReadAsync(boardId, ct);
    }

    /// <summary>Archived boards are hidden from the sidebar's main list and read-only until restored.</summary>
    public async Task<BoardDto> SetArchivedAsync(Guid boardId, bool archived, CancellationToken ct)
    {
        await access.RequireAsync(Permission.BoardArchive, boardId, ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.LockBoardAsync(boardId, ct);
        var board = await db.Boards.SingleAsync(b => b.Id == boardId, ct);
        if (board.IsArchived != archived)
            log.Add(boardId, BoardSubject.Board, archived ? BoardAction.Archived : BoardAction.Unarchived, board.Name);
        board.IsArchived = archived;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        await events.BoardChangedAsync(boardId, ct); // read-only now (or again editable)
        return await ReadAsync(boardId, ct);
    }

    /// <summary>
    /// Deletes an archived board for good (#172, business-rules#Boards): its tickets with their comments, history,
    /// attachments and notifications, its recurring tickets, columns, labels, members and the invites that were only for it. People stay.
    /// What was deleted on it before goes too: nothing of a deleted board can be put back.
    /// <list type="bullet">
    /// <item>One transaction. The first statement locks the board row and checks it is still archived, so a
    /// restore at the same moment either happens first (then this refuses) or waits and finds nothing.</item>
    /// <item>Tickets and recurring tickets go first, on their own: they point at the board's columns with
    /// RESTRICT. Postgres does get the board's cascade alone right today (checked), but this way nothing
    /// depends on the order it runs those cascades in.</item>
    /// <item>The files after the commit, as a ticket delete does; one that can't be removed is left for the
    /// daily orphan sweep, like a file uploaded at the same moment.</item>
    /// </list>
    /// </summary>
    public async Task DeleteAsync(Guid boardId, CancellationToken ct)
    {
        await access.RequireAsync(Permission.BoardDelete, boardId, ct);
        string prefix;
        List<Guid> files;
        await using (var tx = await db.Database.BeginTransactionAsync(ct))
        {
            // A no-op update: it takes the row lock until the commit.
            if (await db.Boards.Where(b => b.Id == boardId && b.IsArchived)
                    .ExecuteUpdateAsync(s => s.SetProperty(b => b.IsArchived, true), ct) == 0)
                throw new ConflictException("BOARD_NOT_ARCHIVED", "Only an archived board can be deleted. Archive it first.");
            prefix = await db.Boards.Where(b => b.Id == boardId).Select(b => b.Prefix).SingleAsync(ct);
            files = await db.Attachments.WithDeleted().Where(a => a.BoardId == boardId).Select(a => a.Id).ToListAsync(ct);
            await db.Tickets.WithDeleted().Where(t => t.BoardId == boardId).ExecuteDeleteAsync(ct);
            await db.Attachments.WithDeleted().Where(a => a.BoardId == boardId).ExecuteDeleteAsync(ct); // images without a ticket (#217)
            await db.RecurringTasks.WithDeleted().Where(r => r.BoardId == boardId).ExecuteDeleteAsync(ct);
            // An invite that was only about this board has no reason left (#190). One a Workspace Admin made, or with other
            // boards on it, only loses this board (cascade).
            await db.Invites.Where(i => i.AcceptedAt == null && !i.ByWorkspaceAdmin
                    && i.Boards.Any(b => b.BoardId == boardId) && i.Boards.All(b => b.BoardId == boardId))
                .ExecuteDeleteAsync(ct);
            await db.Boards.Where(b => b.Id == boardId).ExecuteDeleteAsync(ct);
            await tx.CommitAsync(ct);
        }
        var removed = files.Count(storage.Delete);
        logger.LogInformation("Board {BoardId} ({Prefix}) deleted for good by user {UserId}: {Files} files removed, {Left} left for the sweep",
            boardId, prefix, currentUser.UserId, removed, files.Count - removed);
        await events.BoardChangedAsync(boardId, ct); // open tabs reload it and find it gone
    }

    /// <summary>The board as the API returns it; for services that changed it (columns). No permission check.</summary>
    internal async Task<BoardDto> ReadAsync(Guid boardId, CancellationToken ct)
    {
        var board = await db.Boards.AsNoTracking().Where(b => b.Id == boardId)
            .Select(b => new
            {
                b.Id, b.Name, b.Subtitle, b.Prefix, b.IsArchived, b.TicketCounter, b.FieldOrder, b.HiddenFields,
                Columns = b.Columns.OrderBy(c => c.Position)
                    .Select(c => new ColumnDto(c.Id, c.Name, c.Category, c.Position)).ToList(),
            })
            .SingleAsync(ct);

        var permissions = await access.BoardPermissionsAsync(boardId, ct);
        var custom = await db.CustomFields.AsNoTracking().Where(f => f.BoardId == boardId).OrderBy(f => f.CreatedAt).ThenBy(f => f.Id)
            .Select(f => new
            {
                f.Id, f.Name, f.Type,
                Options = f.Options.OrderBy(o => o.Position).Select(o => new FieldOptionDto(o.Id, o.Name)).ToList(),
            })
            .ToDictionaryAsync(f => CustomField.KeyOf(f.Id), ct);
        var fields = TicketFields.Arrange(board.FieldOrder, board.HiddenFields, [.. TicketFields.BuiltIn, .. custom.Keys])
            .Select(f => custom.TryGetValue(f.Key, out var own)
                ? new BoardFieldDto(f.Key, f.IsHidden, own.Name, own.Type, own.Type == CustomFieldType.Dropdown ? own.Options : null)
                : new BoardFieldDto(f.Key, f.IsHidden)).ToList();
        return new BoardDto(board.Id, board.Name, board.Subtitle, board.Prefix, board.IsArchived, board.TicketCounter > 0, board.Columns, permissions, fields);
    }

    private static (string Name, string Prefix, string? Subtitle) Validate(string name, string prefix, string? subtitle = null)
    {
        name = name.Trim();
        prefix = prefix.Trim();
        // Checked before uppercasing: ToUpperInvariant maps some non-ASCII letters into A-Z ("ı" to "I").
        var asciiLetters = prefix.All(char.IsAsciiLetter);
        prefix = prefix.ToUpperInvariant();
        var errors = new Dictionary<string, string[]>();
        if (name.Length is 0 or > Board.MaxNameLength)
            errors["name"] = [$"Use 1 to {Board.MaxNameLength} characters."];
        if (!asciiLetters || !Board.IsValidPrefix(prefix))
            errors["prefix"] = ["Use 2 to 6 letters, A to Z."];
        // One line: a pasted line break becomes a space, other control characters go (Postgres refuses \0).
        subtitle = subtitle is null ? null
            : string.Join(' ', new string([.. subtitle.Where(c => char.IsWhiteSpace(c) || !char.IsControl(c))]).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (subtitle?.Length > Board.MaxSubtitleLength)
            errors["subtitle"] = [$"Use at most {Board.MaxSubtitleLength} characters."];
        if (errors.Count > 0)
            throw new ValidationException("VALIDATION_FAILED", "Some fields are invalid.", errors);
        return (name, prefix, subtitle);
    }

    private async Task EnsurePrefixFreeAsync(string prefix, Guid? exceptBoardId, CancellationToken ct)
    {
        if (await db.Boards.AnyAsync(b => b.Prefix == prefix && b.Id != exceptBoardId, ct))
            throw PrefixTaken(prefix);
    }

    /// <summary>
    /// The unique index decides between two boards taking the same prefix at the same moment. The
    /// provider's exception type isn't visible here (no Npgsql in Application), so a failed write is
    /// turned into PREFIX_TAKEN only when the prefix now really is taken.
    /// </summary>
    private async Task<int> PrefixRaceAsync(string prefix, Func<Task<int>> write)
    {
        try
        {
            return await write();
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not DomainException)
        {
            // In UpdateAsync this is inside a transaction: SaveChanges went back to its own savepoint, so it can still ask.
            if (await db.Boards.AsNoTracking().AnyAsync(b => b.Prefix == prefix))
                throw PrefixTaken(prefix);
            throw;
        }
    }

    private static ConflictException PrefixLocked() =>
        new("PREFIX_LOCKED", "The prefix can't change anymore: tickets on this board already have keys with it.");

    private static ConflictException PrefixTaken(string prefix) =>
        new("PREFIX_TAKEN", $"Another board already uses the prefix {prefix}.");
}
