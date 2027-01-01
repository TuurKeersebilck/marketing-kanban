using MarketingKanban.Application.Abstractions;
using MarketingKanban.Application.Attachments;
using MarketingKanban.Application.Authorization;
using MarketingKanban.Application.Notifications;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;
using MarketingKanban.Domain.Exceptions;
using MarketingKanban.Domain.Ordering;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace MarketingKanban.Application.Tickets;

/// <summary><paramref name="AvatarUrl"/>: the profile picture (#139), null for initials.</summary>
public sealed record UserRefDto(Guid Id, string DisplayName, string? AvatarUrl);

/// <summary>A disabled assignee stays on the ticket, marked (business-rules#Users).</summary>
public sealed record AssigneeDto(Guid Id, string DisplayName, bool IsDisabled, string? AvatarUrl);

/// <summary>A lane change on the board grouped by assignee: null is the Unassigned lane.</summary>
public sealed record LaneChange(Guid? From, Guid? To);

public sealed record TicketLabelDto(Guid Id, string Name, LabelColor Color);

public sealed record TicketDto(
    Guid Id,
    Guid BoardId,
    Guid ColumnId,
    int Number,
    string Key,
    string Title,
    /// <summary>Sanitized HTML; null when there is none. Always null in board and backlog lists.</summary>
    string? Description,
    DateOnly? DueDate,
    TicketPriority? Priority,
    string Position,
    bool IsArchived,
    /// <summary>When it was archived; null while active.</summary>
    DateTimeOffset? ArchivedAt,
    DateTimeOffset? CompletedAt,
    UserRefDto CreatedBy,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    uint Version,
    /// <summary>In the order they were assigned.</summary>
    IReadOnlyList<AssigneeDto> Assignees,
    /// <summary>By name.</summary>
    IReadOnlyList<TicketLabelDto> Labels,
    /// <summary>What the card shows without opening the ticket (#88): a description, checklist progress, counts.</summary>
    TicketBadgesDto Badges,
    /// <summary>By name. Null in board and backlog lists: read the ticket.</summary>
    IReadOnlyList<AssigneeDto>? Watchers = null,
    /// <summary>Who asked for it (#194). Null in board and backlog lists, like the watchers.</summary>
    AssigneeDto? Reporter = null,
    /// <summary>What is filled in in the board's own fields (#197). Null in lists, like the watchers.</summary>
    IReadOnlyList<TicketFieldValueDto>? Fields = null);

/// <param name="FieldId">Its name, type and options are on the board (BoardFieldDto).</param>
/// <param name="Value">As <see cref="CustomField.TryRead"/> writes it; for a dropdown the option's id.</param>
public sealed record TicketFieldValueDto(Guid FieldId, string Value);

/// <param name="Attachments">Files in the list; inline images of the description don't count.</param>
public sealed record TicketBadgesDto(bool HasDescription, int ChecklistDone, int ChecklistTotal, int Comments, int Attachments);

public sealed record TicketActivityDto(
    Guid Id,
    TicketActivityType Type,
    /// <summary>Null: done by the app itself (recurrence, auto-archive).</summary>
    UserRefDto? Actor,
    string? OldValue,
    string? NewValue,
    DateTimeOffset CreatedAt,
    /// <summary>For a custom field: its name at the time.</summary>
    string? FieldName = null);

/// <summary>A board on the My tasks page: its columns for the status picker, and whether the caller may move its tickets.</summary>
public sealed record MyTasksBoardDto(Guid Id, string Name, string Prefix, IReadOnlyList<Boards.ColumnDto> Columns, bool CanEdit);

/// <summary>The caller's open tickets (#34), soonest due first, undated last.</summary>
public sealed record MyTasksDto(IReadOnlyList<MyTasksBoardDto> Boards, IReadOnlyList<TicketDto> Tickets);

/// <summary>The calendar of all boards (#256).</summary>
/// <param name="Boards">Those the tickets are on.</param>
/// <param name="People">For the assignee filter: who can be assigned on a board the caller sees, and who still is on a ticket with a due date there.</param>
public sealed record CalendarDto(IReadOnlyList<MyTasksBoardDto> Boards, IReadOnlyList<TicketDto> Tickets, IReadOnlyList<UserRefDto> People);

/// <summary>
/// Tickets (business-rules#Tickets). Every query is scoped to the board in the URL, after the
/// permission check on that board: a ticket of another board is 404 <c>TICKET_NOT_FOUND</c>. Every
/// change writes its activity in the same SaveChanges (one transaction).
/// </summary>
public sealed partial class TicketService(
    IAppDbContext db, IAccessService access, ICurrentUser currentUser, TimeProvider time, IDescriptionSanitizer sanitizer,
    TicketNotifier notifier, Realtime.IBoardEvents events, ITicketSearch search, ILogger<TicketService> logger)
{
    /// <summary>
    /// My tasks (business-rules#My tasks, #34): active tickets assigned to the caller, not in a Done column,
    /// on boards they can see that aren't archived. Grouping by due date is the page's (workspace "today").
    /// </summary>
    public async Task<MyTasksDto> MyTasksAsync(CancellationToken ct)
    {
        var me = currentUser.UserId!.Value;
        var visible = (await access.VisibleBoardsAsync(ct)).Where(b => !b.IsArchived);
        var tickets = db.Tickets.AsNoTracking()
            .Where(t => !t.IsArchived && t.Column.Category != ColumnCategory.Done
                        && visible.Any(b => b.Id == t.BoardId)
                        && db.TicketAssignees.Any(a => a.TicketId == t.Id && a.UserId == me))
            .OrderBy(t => t.DueDate == null).ThenBy(t => t.DueDate).ThenBy(t => t.Board.Name).ThenBy(t => t.Number);
        var list = await Project(tickets, withDescription: false).ToListAsync(ct);
        return new MyTasksDto(await BoardsOfAsync(list, me, ct), list);
    }

    /// <summary>More than the six weeks a month can touch; a longer period is refused.</summary>
    public const int MaxCalendarDays = 62;

    /// <summary>
    /// The calendar of all boards (business-rules#Calendar, #256): active tickets due from <paramref name="from"/> through
    /// <paramref name="to"/>, done and backlog ones included, on boards the caller can see that aren't archived. With
    /// <paramref name="q"/> only those a board's search box would find; text too short to search for leaves nothing out.
    /// </summary>
    public async Task<CalendarDto> CalendarAsync(DateOnly from, DateOnly to, string? q, CancellationToken ct)
    {
        if (to < from || to.DayNumber - from.DayNumber >= MaxCalendarDays)
            throw new ValidationException("VALIDATION_FAILED", "Some fields are invalid.",
                new Dictionary<string, string[]> { ["to"] = [$"At most {MaxCalendarDays} days, starting at from."] });
        var me = currentUser.UserId!.Value;
        var visible = (await access.VisibleBoardsAsync(ct)).Where(b => !b.IsArchived);
        var tickets = db.Tickets.AsNoTracking()
            .Where(t => !t.IsArchived && t.DueDate >= from && t.DueDate <= to && visible.Any(b => b.Id == t.BoardId));
        if (Search.SearchService.Parse(q) is { } query)
        {
            var found = await search.IdsAsync(tickets, query, Search.SearchService.BoardLimit, ct);
            tickets = tickets.Where(t => found.Contains(t.Id));
        }
        var list = await Project(tickets.OrderBy(t => t.DueDate).ThenBy(t => t.Board.Name).ThenBy(t => t.Number), withDescription: false)
            .AsSplitQuery().ToListAsync(ct);

        // Not only the people on these tickets: the filter must offer the same names in every month.
        var assignable = Assignees.AssignableOnAny(db, visible);
        var people = await db.Users.AsNoTracking()
            .Where(u => assignable.Any(a => a.Id == u.Id)
                        || db.Tickets.Any(t => !t.IsArchived && t.DueDate != null && t.Assignees.Any(a => a.UserId == u.Id) && visible.Any(b => b.Id == t.BoardId)))
            .OrderBy(u => u.DisplayName).ThenBy(u => u.Id)
            .Select(u => new UserRefDto(u.Id, u.DisplayName, User.AvatarUrlOf(u.Id, u.HasAvatar, u.AvatarVersion))).ToListAsync(ct);
        return new CalendarDto(await BoardsOfAsync(list, me, ct), list, people);
    }

    /// <summary>The boards these tickets are on, by name, with what the caller may do there.</summary>
    private async Task<IReadOnlyList<MyTasksBoardDto>> BoardsOfAsync(IReadOnlyList<TicketDto> tickets, Guid me, CancellationToken ct)
    {
        var boardIds = tickets.Select(t => t.BoardId).Distinct().ToList();
        // The caller's roles in the same query: one permission check per board would be a query each.
        var workspaceRole = await db.Users.Where(u => u.Id == me).Select(u => u.WorkspaceRole).SingleAsync(ct);
        var boards = await db.Boards.AsNoTracking().Where(b => boardIds.Contains(b.Id)).OrderBy(b => b.Name)
            .Select(b => new
            {
                b.Id, b.Name, b.Prefix, b.IsArchived,
                Role = b.Members.Where(m => m.UserId == me).Select(m => (BoardRole?)m.Role).FirstOrDefault(),
                Columns = b.Columns.OrderBy(c => c.Position).Select(c => new Boards.ColumnDto(c.Id, c.Name, c.Category, c.Position)).ToList(),
            })
            .ToListAsync(ct);
        return boards.Select(b => new MyTasksBoardDto(b.Id, b.Name, b.Prefix, b.Columns,
            RolePermissions.Grants(workspaceRole, b.Role, Permission.TicketEdit, b.IsArchived))).ToList();
    }

    /// <summary>The Archived tab's page (#37): it grows for ever (auto-archive), the board doesn't.</summary>
    public const int ArchivedPageSize = 100;
    public const int MaxArchivedPage = 500;

    /// <summary>
    /// Active tickets in board order (all of them), or archived ones most recently archived first, one page:
    /// <paramref name="limit"/> rows (default <see cref="ArchivedPageSize"/>) after the cursor
    /// (<paramref name="beforeArchivedAt"/> and <paramref name="beforeNumber"/> of the last row shown).
    /// Split into one query per collection: with several assignees and labels per ticket a single query
    /// returns and sorts their product (measured: half the time on a 500-ticket board). The parts aren't
    /// one snapshot; a change landing between them shows on the next load or live update.
    /// </summary>
    public async Task<IReadOnlyList<TicketDto>> ListAsync(Guid boardId, bool archived, CancellationToken ct,
        DateTimeOffset? beforeArchivedAt = null, int? beforeNumber = null, int? limit = null)
    {
        await access.RequireAsync(Permission.BoardView, boardId, ct);
        var tickets = db.Tickets.AsNoTracking().Where(t => t.BoardId == boardId && t.IsArchived == archived);
        if (archived)
        {
            ValidatePage(beforeArchivedAt, beforeNumber, limit);
            if (beforeArchivedAt is { } at && beforeNumber is { } number)
                tickets = tickets.Where(t => t.ArchivedAt < at || (t.ArchivedAt == at && t.Number < number));
            tickets = tickets.OrderByDescending(t => t.ArchivedAt).ThenByDescending(t => t.Number).Take(limit ?? ArchivedPageSize);
        }
        else
        {
            if (beforeArchivedAt is not null || beforeNumber is not null || limit is not null)
                throw new ValidationException("VALIDATION_FAILED", "Some fields are invalid.",
                    new Dictionary<string, string[]> { ["archived"] = ["Only archived tickets come in pages; the board list is always whole."] });
            tickets = tickets.OrderBy(t => t.Column.Position).ThenBy(t => t.Position).ThenBy(t => t.Number);
        }
        return await Project(tickets, withDescription: false).AsSplitQuery().ToListAsync(ct);
    }

    private static void ValidatePage(DateTimeOffset? beforeArchivedAt, int? beforeNumber, int? limit)
    {
        var errors = new Dictionary<string, string[]>();
        if (limit is < 1 or > MaxArchivedPage)
            errors["limit"] = [$"Between 1 and {MaxArchivedPage}."];
        if (beforeArchivedAt.HasValue != beforeNumber.HasValue)
            errors["before"] = ["Give both beforeArchivedAt and beforeNumber, or neither."];
        if (errors.Count > 0)
            throw new ValidationException("VALIDATION_FAILED", "Some fields are invalid.", errors);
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
        var one = db.Tickets.Where(t => t.BoardId == boardId && t.Number == number);
        try
        {
            return await ReadOneAsync(one, ct);
        }
        catch (NotFoundException)
        {
            // An old link or bookmark: say what happened instead of "not found".
            if (await one.OnlyDeleted().AnyAsync(ct))
                throw new NotFoundException("TICKET_DELETED", "This ticket was deleted.");
            throw;
        }
    }

    /// <summary>Newest first; rows of one edit in the order they were written (title, due date, priority).</summary>
    public async Task<IReadOnlyList<TicketActivityDto>> ActivityAsync(Guid boardId, Guid ticketId, CancellationToken ct)
    {
        await access.RequireAsync(Permission.BoardView, boardId, ct);
        if (!await db.Tickets.AnyAsync(t => t.Id == ticketId && t.BoardId == boardId, ct))
            throw NotFound();
        return await db.TicketActivity.AsNoTracking().Where(a => a.TicketId == ticketId)
            .OrderByDescending(a => a.CreatedAt).ThenByDescending(a => a.Step)
            .Select(a => new TicketActivityDto(a.Id, a.Type, a.ActorId == null ? null : new UserRefDto(a.ActorId.Value, a.Actor!.DisplayName, User.AvatarUrlOf(a.ActorId.Value, a.Actor!.HasAvatar, a.Actor!.AvatarVersion)),
                a.OldValue, a.NewValue, a.CreatedAt, a.FieldName))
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
        var number = await NextNumberAsync(boardId, ct);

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
            CreatedById = currentUser.UserId!.Value, ReporterId = currentUser.UserId!.Value, CreatedAt = now, UpdatedAt = now,
        };
        db.Tickets.Add(ticket);
        db.TicketWatchers.Add(new TicketWatcher { TicketId = ticket.Id, UserId = ticket.CreatedById, AddedAt = now });
        Log(boardId, ticket.Id, TicketActivityType.Created, null, title, now);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await ChangedAsync(boardId, ticket.Id, ct);
    }

    /// <summary>
    /// A copy of a ticket (#258), made by the caller: right below it, or for a done or archived one at the bottom of the
    /// first Unstarted column (else the first Started one, else the backlog), so the copy isn't done right away. Copied: title, description (its checklists
    /// unticked, its images shared, see <see cref="Attachments.InlineImages"/>), priority, labels, custom fields, and the
    /// assignees who can still be assigned. Not: due date, comments, files, watchers and history.
    /// </summary>
    public async Task<TicketDto> DuplicateAsync(Guid boardId, Guid ticketId, CancellationToken ct)
    {
        await access.RequireAsync(Permission.TicketCreate, boardId, ct);
        var me = currentUser.UserId!.Value;
        var now = time.GetUtcNow();

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var number = await NextNumberAsync(boardId, ct); // and with it the board lock: positions, labels and fields stay as they are
        var original = await db.Tickets.AsNoTracking().Where(t => t.Id == ticketId && t.BoardId == boardId).Select(t => new
        {
            t.Number, t.Board.Prefix, t.Title, t.Description, t.Priority, t.ColumnId, t.IsArchived,
            Assignees = t.Assignees.OrderBy(a => a.AssignedAt).ThenBy(a => a.User.DisplayName).Select(a => a.UserId).ToList(),
            Labels = t.Labels.Select(l => l.LabelId).ToList(),
            Fields = t.FieldValues.Select(v => new { v.FieldId, v.OptionId, v.Value }).ToList(),
        }).AsSplitQuery().SingleOrDefaultAsync(ct) ?? throw NotFound();

        var columns = await db.Columns.Where(c => c.BoardId == boardId).OrderBy(c => c.Position)
            .Select(c => new { c.Id, c.Category }).ToListAsync(ct);
        var below = !original.IsArchived && columns.Single(c => c.Id == original.ColumnId).Category != ColumnCategory.Done;
        var columnId = below
            ? original.ColumnId
            : (columns.FirstOrDefault(c => c.Category == ColumnCategory.Unstarted)
                ?? columns.FirstOrDefault(c => c.Category == ColumnCategory.Started)
                ?? columns.First(c => c.Category == ColumnCategory.Backlog)).Id; // every board has one
        var id = Guid.NewGuid();
        var others = await InOrderAsync(columnId, except: id, ct);
        var (position, rebalanced) = await PlaceAsync(others, below ? others.FindIndex(t => t.Id == ticketId) + 1 : others.Count, id, ct);

        var copy = new Ticket
        {
            Id = id, BoardId = boardId, ColumnId = columnId, Number = number, Title = CopyTitle(original.Title),
            Priority = original.Priority, Position = position,
            CreatedById = me, ReporterId = me, CreatedAt = now, UpdatedAt = now,
        };
        copy.SetDescription(sanitizer.Untick(original.Description), sanitizer);
        db.Tickets.Add(copy);
        var assignable = await Assignable(boardId).Where(u => original.Assignees.Contains(u.Id)).Select(u => u.Id).ToListAsync(ct);
        var assignees = original.Assignees.Where(assignable.Contains).ToList();
        // A microsecond apart, the smallest step the database keeps: they show in the order they were assigned.
        db.TicketAssignees.AddRange(assignees.Select((userId, i) => new TicketAssignee { TicketId = id, UserId = userId, AssignedAt = now.AddMicroseconds(i) }));
        db.TicketWatchers.AddRange(assignees.Union([me]).Select(userId => new TicketWatcher { TicketId = id, UserId = userId, AddedAt = now }));
        db.TicketLabels.AddRange(original.Labels.Select(labelId => new TicketLabel { TicketId = id, LabelId = labelId }));
        db.TicketFieldValues.AddRange(original.Fields.Select(f => new TicketFieldValue { TicketId = id, FieldId = f.FieldId, OptionId = f.OptionId, Value = f.Value }));
        Log(boardId, id, TicketActivityType.CreatedAsCopy, null, Ticket.FormatKey(original.Prefix, original.Number), now);
        await db.SaveChangesAsync(ct);

        foreach (var userId in assignees) // after the save: the notifier looks the ticket up
            await notifier.QueueAsync(id, NotificationEvent.Assigned, "assigned you", ct, onlyTo: userId);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        if (rebalanced)
            await events.BoardChangedAsync(boardId, ct); // every card in the column got a new position
        return await ChangedAsync(boardId, id, ct);
    }

    private const string CopySuffix = " (copy)";

    /// <summary>"Launch post (copy)". A copy of a copy doesn't get it twice, and a title without room for it is cut.</summary>
    private static string CopyTitle(string title)
    {
        if (title.EndsWith(CopySuffix, StringComparison.Ordinal))
            return title;
        var room = Ticket.MaxTitleLength - CopySuffix.Length;
        if (title.Length > room)
            title = title[..(char.IsHighSurrogate(title[room - 2]) ? room - 2 : room - 1)].TrimEnd() + "…"; // never half an emoji
        return title + CopySuffix;
    }

    /// <summary>The board's next ticket number. Locks the board until the caller's transaction ends, like <see cref="LockBoardAsync"/>.</summary>
    private async Task<int> NextNumberAsync(Guid boardId, CancellationToken ct)
    {
        await db.Boards.Where(b => b.Id == boardId)
            .ExecuteUpdateAsync(s => s.SetProperty(b => b.TicketCounter, b => b.TicketCounter + 1), ct);
        return await db.Boards.Where(b => b.Id == boardId).Select(b => b.TicketCounter).SingleAsync(ct);
    }

    /// <summary>
    /// Sets title, due date and priority. <paramref name="version"/> is the one the caller last read:
    /// if the ticket changed since, 409 <c>TICKET_CHANGED</c> and nothing is saved.
    /// </summary>
    public async Task<TicketDto> UpdateAsync(Guid boardId, Guid ticketId, string title, string? description,
        DateOnly? dueDate, TicketPriority? priority, uint version, CancellationToken ct)
    {
        await access.RequireAsync(Permission.TicketEdit, boardId, ct);
        title = ValidTitle(title);
        description = sanitizer.Sanitize(description, boardId);
        if (description?.Length > Ticket.MaxDescriptionLength)
            throw new ValidationException("VALIDATION_FAILED", "Some fields are invalid.",
                new Dictionary<string, string[]> { ["description"] = ["This description is too long."] });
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
            Log(boardId, ticket.Id, TicketActivityType.TitleChanged, ticket.Title, ticket.Title = title, now);
        if (ticket.Description != description)
        {
            ticket.SetDescription(description, sanitizer);
            await LogDescriptionChangeAsync(boardId, ticket.Id, now, ct);
        }
        if (ticket.DueDate != dueDate)
        {
            await notifier.QueueAsync(ticket.Id, NotificationEvent.DueDateChanged, TicketNotifier.DueDateText(ticket.DueDate, dueDate), ct);
            Log(boardId, ticket.Id, TicketActivityType.DueDateChanged, Text(ticket.DueDate), Text(ticket.DueDate = dueDate), now);
        }
        if (ticket.Priority != priority)
            Log(boardId, ticket.Id, TicketActivityType.PriorityChanged, ticket.Priority?.ToString(), (ticket.Priority = priority)?.ToString(), now);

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
        return await ChangedAsync(boardId, ticketId, ct);
    }

    /// <summary>
    /// A drag on the calendar (#256): another due date and nothing else. Without the row version, because the calendar doesn't
    /// show the rest of the ticket: someone's edit of the title at the same moment must not stop it, nor be undone by it.
    /// Instead it says which date it moves the ticket from, so it never overwrites a date someone else chose meanwhile, also
    /// not with Undo. One statement that checks it all, like archive.
    /// </summary>
    public async Task<TicketDto> MoveDueDateAsync(Guid boardId, Guid ticketId, DateOnly from, DateOnly to, CancellationToken ct)
    {
        await access.RequireAsync(Permission.TicketEdit, boardId, ct);
        if (from == to)
            return await ReadAsync(boardId, ticketId, ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var now = time.GetUtcNow();
        var moved = await db.Tickets.Where(t => t.Id == ticketId && t.BoardId == boardId && !t.IsArchived && t.DueDate == from)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.DueDate, to).SetProperty(t => t.UpdatedAt, now), ct);
        if (moved == 0)
        {
            var archived = await db.Tickets.Where(t => t.Id == ticketId && t.BoardId == boardId)
                .Select(t => (bool?)t.IsArchived).SingleOrDefaultAsync(ct) ?? throw NotFound();
            throw archived
                ? new ConflictException("TICKET_ARCHIVED", "Archived tickets are read-only. Restore it to change it.")
                : new ConflictException("DUE_DATE_CHANGED", "The due date of this ticket was changed meanwhile.");
        }
        await notifier.QueueAsync(ticketId, NotificationEvent.DueDateChanged, TicketNotifier.DueDateText(from, to), ct);
        Log(boardId, ticketId, TicketActivityType.DueDateChanged, Text(from), Text(to), now);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await ChangedAsync(boardId, ticketId, ct);
    }

    /// <summary>
    /// Archive hides the ticket from the board and backlog; restore puts it back at the bottom of its
    /// column, or with <paramref name="inPlace"/> (Undo on the archive toast, #89) where it was: an archived
    /// ticket keeps its position and moves place around it, so that spot is still free. Doing what is
    /// already done is a no-op, so an Undo after someone else restored it changes nothing. Not a content edit, so no version check: one
    /// statement without the xmin condition, so an edit saved at the same moment doesn't make it fail.
    /// The state is re-checked in the statement, so two archives at once log one Archived.
    /// </summary>
    public async Task<TicketDto> SetArchivedAsync(Guid boardId, Guid ticketId, bool archived, CancellationToken ct,
        bool inPlace = false)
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
            var position = archived || inPlace ? ticket.Position : await BottomOfAsync(ticket.ColumnId, ticketId, ct);
            var changed = await db.Tickets.Where(t => t.Id == ticketId && t.IsArchived != archived)
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.IsArchived, archived)
                    .SetProperty(t => t.ArchivedAt, archived ? now : null)
                    .SetProperty(t => t.RestoredAt, t => archived ? t.RestoredAt : now)
                    .SetProperty(t => t.Position, position).SetProperty(t => t.UpdatedAt, now), ct);
            if (changed == 1)
            {
                Log(boardId, ticketId, archived ? TicketActivityType.Archived : TicketActivityType.Restored, null, null, now);
                await db.SaveChangesAsync(ct);
            }
        }
        await tx.CommitAsync(ct);
        return await ChangedAsync(boardId, ticketId, ct);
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
    /// <param name="lane">On the board grouped by assignee: the lane it left and the lane it was dropped in.
    /// Only for a ticket with at most one assignee, who must still be <c>lane.From</c>.</param>
    public Task<TicketDto> MoveAsync(Guid boardId, Guid ticketId, Guid columnId, Guid? beforeId, Guid? afterId,
        CancellationToken ct, LaneChange? lane = null) => MoveCoreAsync(boardId, ticketId, columnId, beforeId, afterId, lane, ct);

    /// <summary>
    /// "Move to board" from the Backlog tab: the bottom of the board's first Unstarted column, or of its
    /// first column outside the backlog when it has no Unstarted one (every board keeps a Done column).
    /// Only for a ticket still in the backlog, checked under the board lock, so a stale backlog page
    /// can't pull back a ticket someone already moved on.
    /// </summary>
    public Task<TicketDto> MoveToBoardAsync(Guid boardId, Guid ticketId, CancellationToken ct) =>
        MoveCoreAsync(boardId, ticketId, null, null, null, null, ct);

    /// <param name="columnId">The target column; null means "to the board" (see <see cref="MoveToBoardAsync"/>).</param>
    private async Task<TicketDto> MoveCoreAsync(Guid boardId, Guid ticketId, Guid? columnId, Guid? beforeId, Guid? afterId,
        LaneChange? lane, CancellationToken ct)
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
        var columns = await ColumnsAsync(boardId, ct);
        var from = columns.Single(c => c.Id == ticket.ColumnId);
        var to = columnId is { } targetId
            ? columns.SingleOrDefault(c => c.Id == targetId) ?? throw ColumnNotFound()
            : from.Category != ColumnCategory.Backlog
                ? throw new ConflictException("TICKET_NOT_IN_BACKLOG", "This ticket is already on the board.")
                : columns.FirstOrDefault(c => c.Category == ColumnCategory.Unstarted)
                    ?? columns.First(c => c.Category != ColumnCategory.Backlog);

        var others = await InOrderAsync(to.Id, except: ticketId, ct);
        var (position, rebalanced) = await PlaceAsync(others, SlotOf(others, beforeId, afterId), ticketId, ct);

        var now = time.GetUtcNow();
        await PutInColumnAsync(boardId, ticketId, from, to, position, now, ct);
        if (lane is not null && lane.From != lane.To)
            await ChangeLaneAsync(boardId, ticketId, lane, now, ct);
        await SaveOrNotFoundAsync(ticketId, ct);
        await tx.CommitAsync(ct);
        if (rebalanced)
            await events.BoardChangedAsync(boardId, ct); // every card in the column got a new position
        return await ChangedAsync(boardId, ticketId, ct);
    }

    private sealed record ColumnRef(Guid Id, string Name, ColumnCategory Category);

    private Task<List<ColumnRef>> ColumnsAsync(Guid boardId, CancellationToken ct) =>
        db.Columns.Where(c => c.BoardId == boardId).OrderBy(c => c.Position).Select(c => new ColumnRef(c.Id, c.Name, c.Category)).ToListAsync(ct);

    private static NotFoundException LabelNotFound() => new("LABEL_NOT_FOUND", "Label not found.");

    private static NotFoundException ColumnNotFound() => new("COLUMN_NOT_FOUND", "Column not found.");

    /// <summary>
    /// Index in <paramref name="others"/> to insert at. No ticket above (beforeId null) is a drop at the top, also when
    /// the ticket below has left meanwhile; a ticket above that isn't here any more falls back to the bottom.
    /// </summary>
    private static int SlotOf(List<Placed> others, Guid? beforeId, Guid? afterId)
    {
        var above = beforeId is null ? -1 : others.FindIndex(t => t.Id == beforeId);
        var below = afterId is null ? -1 : others.FindIndex(t => t.Id == afterId);
        return above >= 0 ? above + 1
            : below >= 0 ? below
            : beforeId is null && afterId is not null ? 0
            : others.Count;
    }

    /// <summary>A moved ticket's new place, and for another column its completion, activity and notifications. The caller saves.</summary>
    private async Task PutInColumnAsync(Guid boardId, Guid ticketId, ColumnRef from, ColumnRef to, string position, DateTimeOffset now, CancellationToken ct)
    {
        // Statements without the xmin condition, like archive: an edit saved at the same moment must not fail.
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
            Log(boardId, ticketId, TicketActivityType.StatusChanged, from.Name, to.Name, now);
            await notifier.QueueAsync(ticketId, NotificationEvent.StatusChanged, $"moved it from {from.Name} to {to.Name}", ct);
        }
    }

    private sealed record Placed(Guid Id, string Position);

    /// <summary>A column's tickets without this one, in order (archived tickets keep their spots).</summary>
    private Task<List<Placed>> InOrderAsync(Guid columnId, Guid except, CancellationToken ct) =>
        db.Tickets.Where(t => t.ColumnId == columnId && t.Id != except)
            .OrderBy(t => t.Position).ThenBy(t => t.Number).Select(t => new Placed(t.Id, t.Position)).ToListAsync(ct);

    /// <summary>
    /// The position for a ticket at index <paramref name="slot"/> of <paramref name="others"/>. When its key would get longer
    /// than <see cref="RebalanceLength"/>, the others get fresh short ones too (<c>Rebalanced</c>). Under the board lock.
    /// </summary>
    private async Task<(string Position, bool Rebalanced)> PlaceAsync(List<Placed> others, int slot, Guid ticketId, CancellationToken ct)
    {
        var position = FractionalIndex.Between(
            slot > 0 ? others[slot - 1].Position : null,
            slot < others.Count ? others[slot].Position : null);
        if (position.Length <= RebalanceLength)
            return (position, false);

        // Statements without the xmin condition (like archive): a new place isn't a content edit, so an edit
        // saved at the same moment must not make it fail.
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
        return (position, true);
    }

    /// <summary>The single-assignee rule of a lane drag (business-rules#Swimlanes), checked under the board lock.</summary>
    private async Task ChangeLaneAsync(Guid boardId, Guid ticketId, LaneChange lane, DateTimeOffset now, CancellationToken ct)
    {
        var current = await db.TicketAssignees.Where(a => a.TicketId == ticketId)
            .Select(a => new { a.UserId, a.User.DisplayName }).ToListAsync(ct);
        if (current.Count > 1)
            throw new ConflictException("TICKET_MULTI_ASSIGNEE",
                "A ticket with several assignees can't change lane by drag. Change its assignees in the ticket.");
        if (current.SingleOrDefault()?.UserId != lane.From)
            throw new ConflictException("ASSIGNEES_CHANGED", "Someone else changed the assignees of this ticket. The board is reloaded.");
        if (lane.To is { } to)
        {
            await AddAssigneeAsync(boardId, ticketId, to, await AssignableNameAsync(boardId, to, ct), now, ct);
        }
        if (current.SingleOrDefault() is { } old)
        {
            await db.TicketAssignees.Where(a => a.TicketId == ticketId && a.UserId == old.UserId).ExecuteDeleteAsync(ct);
            Log(boardId, ticketId, TicketActivityType.AssigneeRemoved, old.DisplayName, null, now, oldPersonId: old.UserId);
        }
        await db.Tickets.Where(t => t.Id == ticketId).ExecuteUpdateAsync(u => u.SetProperty(t => t.UpdatedAt, now), ct);
    }

    /// <summary>
    /// Who can be assigned on a board: enabled users who can see it, so its members and the workspace
    /// roles that see every board (Workspace Admins). For the assignee pickers, by name.
    /// </summary>
    public async Task<IReadOnlyList<UserRefDto>> AssignableAsync(Guid boardId, CancellationToken ct)
    {
        await access.RequireAsync(Permission.BoardView, boardId, ct);
        return await Assignable(boardId).AsNoTracking().OrderBy(u => u.DisplayName).ThenBy(u => u.Id)
            .Select(u => new UserRefDto(u.Id, u.DisplayName, User.AvatarUrlOf(u.Id, u.HasAvatar, u.AvatarVersion))).ToListAsync(ct);
    }

    /// <summary>Adds an assignee; assigning someone who already is changes nothing.</summary>
    public Task<TicketDto> AssignAsync(Guid boardId, Guid ticketId, Guid userId, CancellationToken ct) =>
        ChangeAssigneeAsync(boardId, ticketId, userId, assign: true, ct);

    /// <summary>Removes an assignee; removing someone who isn't one changes nothing.</summary>
    public Task<TicketDto> UnassignAsync(Guid boardId, Guid ticketId, Guid userId, CancellationToken ct) =>
        ChangeAssigneeAsync(boardId, ticketId, userId, assign: false, ct);

    /// <summary>
    /// Under the board lock (two adds of one person can't both insert) and without the row version: an
    /// assignment isn't a field edit, so an edit saved at the same moment must not make it fail.
    /// </summary>
    private async Task<TicketDto> ChangeAssigneeAsync(Guid boardId, Guid ticketId, Guid userId, bool assign, CancellationToken ct)
    {
        await access.RequireAsync(Permission.TicketEdit, boardId, ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LockBoardAsync(boardId, ct);
        var archived = await db.Tickets.Where(t => t.Id == ticketId && t.BoardId == boardId)
            .Select(t => (bool?)t.IsArchived).SingleOrDefaultAsync(ct) ?? throw NotFound();
        if (archived)
            throw new ConflictException("TICKET_ARCHIVED", "Archived tickets are read-only. Restore it to change it.");

        var assigned = await db.TicketAssignees.AnyAsync(a => a.TicketId == ticketId && a.UserId == userId, ct);
        if (assigned == assign)
            return await ReadAsync(boardId, ticketId, ct);

        var now = time.GetUtcNow();
        if (assign)
        {
            await AddAssigneeAsync(boardId, ticketId, userId, await AssignableNameAsync(boardId, userId, ct), now, ct);
        }
        else
        {
            var name = await db.Users.Where(u => u.Id == userId).Select(u => u.DisplayName).SingleAsync(ct);
            await db.TicketAssignees.Where(a => a.TicketId == ticketId && a.UserId == userId).ExecuteDeleteAsync(ct);
            Log(boardId, ticketId, TicketActivityType.AssigneeRemoved, name, null, now, oldPersonId: userId);
        }
        await db.Tickets.Where(t => t.Id == ticketId).ExecuteUpdateAsync(u => u.SetProperty(t => t.UpdatedAt, now), ct);
        await SaveOrNotFoundAsync(ticketId, ct);
        await tx.CommitAsync(ct);
        return await ChangedAsync(boardId, ticketId, ct);
    }

    private async Task<string> AssignableNameAsync(Guid boardId, Guid userId, CancellationToken ct) =>
        await Assignable(boardId).Where(u => u.Id == userId).Select(u => u.DisplayName).SingleOrDefaultAsync(ct) ?? throw NotAssignable();

    /// <summary>Someone who isn't an assignee yet: assigned, watching, in the activity and told. Under the board lock; the caller saves.</summary>
    private async Task AddAssigneeAsync(Guid boardId, Guid ticketId, Guid userId, string name, DateTimeOffset now, CancellationToken ct)
    {
        db.TicketAssignees.Add(new TicketAssignee { TicketId = ticketId, UserId = userId, AssignedAt = now });
        await WatchAsync(ticketId, userId, now, ct);
        Log(boardId, ticketId, TicketActivityType.AssigneeAdded, null, name, now, newPersonId: userId);
        await notifier.QueueAsync(ticketId, NotificationEvent.Assigned, "assigned you", ct, onlyTo: userId);
    }

    /// <summary>
    /// Sets who asked for the work (#194): someone who can be assigned here. Like an assignment: under the board lock,
    /// without the row version. The new reporter watches the ticket; the old one keeps watching.
    /// </summary>
    public async Task<TicketDto> SetReporterAsync(Guid boardId, Guid ticketId, Guid userId, CancellationToken ct)
    {
        await access.RequireAsync(Permission.TicketEdit, boardId, ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LockBoardAsync(boardId, ct);
        var ticket = await db.Tickets.Where(t => t.Id == ticketId && t.BoardId == boardId)
            .Select(t => new { t.IsArchived, t.ReporterId, Reporter = t.Reporter.DisplayName }).SingleOrDefaultAsync(ct) ?? throw NotFound();
        if (ticket.IsArchived)
            throw new ConflictException("TICKET_ARCHIVED", "Archived tickets are read-only. Restore it to change it.");
        if (ticket.ReporterId == userId)
            return await ReadAsync(boardId, ticketId, ct);

        var name = await Assignable(boardId).Where(u => u.Id == userId).Select(u => u.DisplayName).SingleOrDefaultAsync(ct)
            ?? throw new ValidationException("REPORTER_NOT_ALLOWED", "Only members of this board and Workspace Admins can be the reporter.");
        var now = time.GetUtcNow();
        await db.Tickets.Where(t => t.Id == ticketId)
            .ExecuteUpdateAsync(u => u.SetProperty(t => t.ReporterId, userId).SetProperty(t => t.UpdatedAt, now), ct);
        await WatchAsync(ticketId, userId, now, ct);
        Log(boardId, ticketId, TicketActivityType.ReporterChanged, ticket.Reporter, name, now, oldPersonId: ticket.ReporterId, newPersonId: userId);
        await SaveOrNotFoundAsync(ticketId, ct);
        await tx.CommitAsync(ct);
        return await ChangedAsync(boardId, ticketId, ct);
    }

    /// <summary>
    /// Assignees watch the ticket (business-rules#Notifications); someone who already does keeps their row.
    /// Callers hold the board lock, so two adds can't both insert. Unassigning doesn't unwatch.
    /// </summary>
    private async Task WatchAsync(Guid ticketId, Guid userId, DateTimeOffset now, CancellationToken ct)
    {
        if (!await db.TicketWatchers.AnyAsync(w => w.TicketId == ticketId && w.UserId == userId, ct))
            db.TicketWatchers.Add(new TicketWatcher { TicketId = ticketId, UserId = userId, AddedAt = now });
    }

    /// <summary>Adds a watcher: someone who can be assigned here (enabled, sees the board). One who already watches changes nothing.</summary>
    public Task<TicketDto> AddWatcherAsync(Guid boardId, Guid ticketId, Guid userId, CancellationToken ct) =>
        ChangeWatcherAsync(boardId, ticketId, userId, watch: true, ct);

    /// <summary>Removes a watcher (anyone, disabled ones too); someone who doesn't watch changes nothing.</summary>
    public Task<TicketDto> RemoveWatcherAsync(Guid boardId, Guid ticketId, Guid userId, CancellationToken ct) =>
        ChangeWatcherAsync(boardId, ticketId, userId, watch: false, ct);

    /// <summary>
    /// Watching is personal, not a change to the ticket: no activity, no version, no UpdatedAt, and also on
    /// archived tickets. Under the board lock like assignees, so two adds of one person can't both insert.
    /// </summary>
    private async Task<TicketDto> ChangeWatcherAsync(Guid boardId, Guid ticketId, Guid userId, bool watch, CancellationToken ct)
    {
        await access.RequireAsync(Permission.TicketWatch, boardId, ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LockBoardAsync(boardId, ct);
        if (!await db.Tickets.AnyAsync(t => t.Id == ticketId && t.BoardId == boardId, ct))
            throw NotFound();
        var watching = await db.TicketWatchers.AnyAsync(w => w.TicketId == ticketId && w.UserId == userId, ct);
        if (watching != watch)
        {
            if (watch)
            {
                if (!await Assignable(boardId).AnyAsync(u => u.Id == userId, ct))
                    throw new ValidationException("WATCHER_NOT_ALLOWED", "Only members of this board and Workspace Admins can watch its tickets.");
                db.TicketWatchers.Add(new TicketWatcher { TicketId = ticketId, UserId = userId, AddedAt = time.GetUtcNow() });
                await SaveOrNotFoundAsync(ticketId, ct);
            }
            else
            {
                await db.TicketWatchers.Where(w => w.TicketId == ticketId && w.UserId == userId).ExecuteDeleteAsync(ct);
            }
        }
        await tx.CommitAsync(ct);
        return await ReadAsync(boardId, ticketId, ct);
    }

    /// <summary>A ticket deleted for good meanwhile fails the new rows' FK: 404, not 500.</summary>
    private async Task SaveOrNotFoundAsync(Guid ticketId, CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            if (!await db.Tickets.AnyAsync(t => t.Id == ticketId, CancellationToken.None))
                throw NotFound();
            throw;
        }
    }

    /// <summary>
    /// Fills in one of the board's own fields (#197), or empties it with null. Like labels: under the board lock (a field
    /// deleted at the same moment is a clean 404) and without the row version, so two people filling in different fields
    /// both succeed; in the same field the last one wins.
    /// </summary>
    public async Task<TicketDto> SetFieldAsync(Guid boardId, Guid ticketId, Guid fieldId, string? value, CancellationToken ct)
    {
        await access.RequireAsync(Permission.TicketEdit, boardId, ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LockBoardAsync(boardId, ct);
        var archived = await db.Tickets.Where(t => t.Id == ticketId && t.BoardId == boardId)
            .Select(t => (bool?)t.IsArchived).SingleOrDefaultAsync(ct) ?? throw NotFound();
        if (archived)
            throw new ConflictException("TICKET_ARCHIVED", "Archived tickets are read-only. Restore it to change it.");
        // Only this board's fields: another board's id is "not found", never applied.
        var field = await db.CustomFields.AsNoTracking().Include(f => f.Options).SingleOrDefaultAsync(f => f.Id == fieldId && f.BoardId == boardId, ct)
            ?? throw new NotFoundException("FIELD_NOT_FOUND", "This field doesn't exist anymore.");
        if (!field.TryRead(value, out var stored))
            throw new ValidationException("FIELD_VALUE_INVALID", field.Type switch
            {
                CustomFieldType.Number => "Enter a number with at most 2 decimals, below a trillion.",
                CustomFieldType.Date => "Enter a date between 1900 and 2200.",
                CustomFieldType.Dropdown => "This option doesn't exist anymore. Choose another one.",
                CustomFieldType.Text => $"Use at most {CustomField.MaxTextLength} characters.",
                _ => "This value doesn't fit the field.",
            });

        var row = await db.TicketFieldValues.SingleOrDefaultAsync(v => v.TicketId == ticketId && v.FieldId == fieldId, ct);
        var before = row?.OptionId?.ToString() ?? row?.Value;
        if (before == stored)
            return await ReadAsync(boardId, ticketId, ct);

        if (row is not null && stored is null)
            db.TicketFieldValues.Remove(row);
        else if (stored is not null)
        {
            if (row is null)
                db.TicketFieldValues.Add(row = new TicketFieldValue { TicketId = ticketId, FieldId = fieldId });
            row.OptionId = field.Type == CustomFieldType.Dropdown ? Guid.Parse(stored) : null;
            row.Value = field.Type == CustomFieldType.Dropdown ? null : stored;
        }
        var now = time.GetUtcNow();
        Log(boardId, ticketId, TicketActivityType.FieldChanged, Short(field.Show(before)), Short(field.Show(stored)), now, field.Name);
        await db.Tickets.Where(t => t.Id == ticketId).ExecuteUpdateAsync(u => u.SetProperty(t => t.UpdatedAt, now), ct);
        await SaveOrNotFoundAsync(ticketId, ct);
        await tx.CommitAsync(ct);
        return await ChangedAsync(boardId, ticketId, ct);
    }

    /// <summary>A long text would fill the activity twice, old and new.</summary>
    private static string? Short(string? value) =>
        value?.Length > 100 ? value[..(char.IsHighSurrogate(value[99]) ? 99 : 100)] + "…" : value; // never half an emoji

    /// <summary>Puts a label of this board on the ticket; one it already has changes nothing.</summary>
    public Task<TicketDto> AddLabelAsync(Guid boardId, Guid ticketId, Guid labelId, CancellationToken ct) =>
        ChangeLabelAsync(boardId, ticketId, labelId, add: true, ct);

    /// <summary>Takes a label off; one it doesn't have changes nothing.</summary>
    public Task<TicketDto> RemoveLabelAsync(Guid boardId, Guid ticketId, Guid labelId, CancellationToken ct) =>
        ChangeLabelAsync(boardId, ticketId, labelId, add: false, ct);

    /// <summary>Like assignees: under the board lock (a label deleted at the same moment is a clean 404), no row version.</summary>
    private async Task<TicketDto> ChangeLabelAsync(Guid boardId, Guid ticketId, Guid labelId, bool add, CancellationToken ct)
    {
        await access.RequireAsync(Permission.TicketEdit, boardId, ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LockBoardAsync(boardId, ct);
        var archived = await db.Tickets.Where(t => t.Id == ticketId && t.BoardId == boardId)
            .Select(t => (bool?)t.IsArchived).SingleOrDefaultAsync(ct) ?? throw NotFound();
        if (archived)
            throw new ConflictException("TICKET_ARCHIVED", "Archived tickets are read-only. Restore it to change it.");
        // Only this board's labels: another board's id is "not found", never applied.
        var name = await db.Labels.Where(l => l.Id == labelId && l.BoardId == boardId).Select(l => l.Name).SingleOrDefaultAsync(ct)
            ?? throw LabelNotFound();

        var has = await db.TicketLabels.AnyAsync(tl => tl.TicketId == ticketId && tl.LabelId == labelId, ct);
        if (has == add)
            return await ReadAsync(boardId, ticketId, ct);

        var now = time.GetUtcNow();
        if (add)
        {
            db.TicketLabels.Add(new TicketLabel { TicketId = ticketId, LabelId = labelId });
            Log(boardId, ticketId, TicketActivityType.LabelAdded, null, name, now);
        }
        else
        {
            await db.TicketLabels.Where(tl => tl.TicketId == ticketId && tl.LabelId == labelId).ExecuteDeleteAsync(ct);
            Log(boardId, ticketId, TicketActivityType.LabelRemoved, name, null, now);
        }
        await db.Tickets.Where(t => t.Id == ticketId).ExecuteUpdateAsync(u => u.SetProperty(t => t.UpdatedAt, now), ct);
        await SaveOrNotFoundAsync(ticketId, ct);
        await tx.CommitAsync(ct);
        return await ChangedAsync(boardId, ticketId, ct);
    }

    private IQueryable<User> Assignable(Guid boardId) => Assignees.Assignable(db, boardId);

    private static ValidationException NotAssignable() =>
        new("ASSIGNEE_NOT_ALLOWED", "Only members of this board and Workspace Admins can be assigned.");

    /// <summary>
    /// Gone for everyone at once, with its comments and files, but a Board Admin can put it back for 30 days (#231,
    /// <see cref="Deletions.DeletionService"/>). Its notifications do go for good. The number is not reused.
    /// </summary>
    public async Task DeleteAsync(Guid boardId, Guid ticketId, CancellationToken ct)
    {
        await access.RequireAsync(Permission.TicketDelete, boardId, ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // Of two deletes at once the second waits here and then finds nothing (404). Without the xmin condition: an edit
        // saved at the same moment can't make it fail.
        await LockBoardAsync(boardId, ct);
        var ticket = db.Tickets.Where(t => t.Id == ticketId && t.BoardId == boardId);
        var title = await ticket.Select(t => t.Title).SingleOrDefaultAsync(ct) ?? throw NotFound();
        await DetachSharedImagesAsync(ticketId, ct);
        await notifier.WithdrawAsync(ticketId, null, ct);
        var now = time.GetUtcNow();
        await ticket.MarkDeletedAsync(now, ct);
        var line = Log(boardId, ticketId, TicketActivityType.Deleted, null, null, now);
        db.Deletions.Record(DeletedKind.Ticket, boardId, ticketId, title, currentUser.UserId!.Value, now, line.Id, ticketId);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        await events.TicketDeletedAsync(boardId, ticketId, currentUser.UserId!.Value, ct);
    }

    /// <summary>Images that a copy of its description still shows stay, without a ticket (#217): a deleted ticket's own files don't open.</summary>
    private Task DetachSharedImagesAsync(Guid ticketId, CancellationToken ct) =>
        InlineImages.Shown(db, besides: ticketId).Where(a => a.TicketId == ticketId)
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.TicketId, (Guid?)null), ct);

    /// <summary>
    /// Puts a deleted ticket back (#231), with its number: at the bottom of its column, or in the archive if it was there.
    /// The board can have changed meanwhile, so whether it is completed follows from what the column is now. Auto-archive
    /// counts from now. In the caller's transaction, which holds the board lock; the caller saves.
    /// </summary>
    internal async Task<(string Key, string? Column)> PutBackAsync(Guid boardId, Guid ticketId, CancellationToken ct)
    {
        var one = db.Tickets.OnlyDeleted().Where(t => t.Id == ticketId && t.BoardId == boardId);
        var ticket = await one.Select(t => new
        {
            t.ColumnId, Column = t.Column.Name, t.Column.Category, t.CompletedAt, t.IsArchived, Key = Ticket.FormatKey(t.Board.Prefix, t.Number),
        }).SingleOrDefaultAsync(ct) ?? throw NotFound();
        var now = time.GetUtcNow();
        var position = await BottomOfAsync(ticket.ColumnId, ticketId, ct);
        var completedAt = ticket.Category == ColumnCategory.Done ? ticket.CompletedAt ?? now : (DateTimeOffset?)null;
        await one.ExecuteUpdateAsync(s => s.SetProperty(t => t.DeletedAt, (DateTimeOffset?)null).SetProperty(t => t.Position, position)
            .SetProperty(t => t.CompletedAt, completedAt).SetProperty(t => t.RestoredAt, now).SetProperty(t => t.UpdatedAt, now), ct);
        // With the column: it can be another one than the ticket was deleted from (the backlog, when that one is gone).
        var column = ticket.IsArchived ? null : ticket.Column;
        Log(boardId, ticketId, TicketActivityType.RestoredFromDeleted, null, column, now);
        return (ticket.Key, column);
    }

    /// <summary>
    /// Deletes a deleted ticket for good: what belongs to it goes by the FK cascades. In the caller's transaction, which
    /// holds the board lock. Gives the files to delete once that is committed.
    /// </summary>
    internal async Task<IReadOnlyList<Guid>> RemoveForGoodAsync(Guid ticketId, CancellationToken ct)
    {
        await DetachSharedImagesAsync(ticketId, ct);
        var files = await db.Attachments.WithDeleted().Where(a => a.TicketId == ticketId).Select(a => a.Id).ToListAsync(ct);
        await db.Tickets.OnlyDeleted().Where(t => t.Id == ticketId).ExecuteDeleteAsync(ct);
        return files;
    }

    /// <summary>
    /// <paramref name="withDescription"/> false for lists: cards and backlog rows don't show it, and it can
    /// be long. The panel reads one ticket, which always carries it.
    /// </summary>
    private IQueryable<TicketDto> Project(IQueryable<Ticket> tickets, bool withDescription = true) =>
        tickets.Select(t => new TicketDto(
            t.Id, t.BoardId, t.ColumnId, t.Number, Ticket.FormatKey(t.Board.Prefix, t.Number), t.Title,
            withDescription ? t.Description : null,
            t.DueDate, t.Priority, t.Position, t.IsArchived, t.ArchivedAt, t.CompletedAt,
            new UserRefDto(t.CreatedById, t.CreatedBy.DisplayName, User.AvatarUrlOf(t.CreatedById, t.CreatedBy.HasAvatar, t.CreatedBy.AvatarVersion)), t.CreatedAt, t.UpdatedAt, t.Version,
            t.Assignees.OrderBy(a => a.AssignedAt).ThenBy(a => a.User.DisplayName)
                .Select(a => new AssigneeDto(a.UserId, a.User.DisplayName, a.User.IsDisabled, User.AvatarUrlOf(a.UserId, a.User.HasAvatar, a.User.AvatarVersion))).ToList(),
            t.Labels.OrderBy(l => l.Label.NormalizedName)
                .Select(l => new TicketLabelDto(l.LabelId, l.Label.Name, l.Label.Color)).ToList(),
            new TicketBadgesDto(t.Description != null, t.ChecklistDone, t.ChecklistTotal,
                t.Comments.Count, t.Attachments.Count(a => !a.IsInline)),
            withDescription
                ? t.Watchers.OrderBy(w => w.User.DisplayName).ThenBy(w => w.UserId)
                    .Select(w => new AssigneeDto(w.UserId, w.User.DisplayName, w.User.IsDisabled, User.AvatarUrlOf(w.UserId, w.User.HasAvatar, w.User.AvatarVersion))).ToList()
                : null,
            withDescription
                ? new AssigneeDto(t.ReporterId, t.Reporter.DisplayName, t.Reporter.IsDisabled && t.Reporter.ErasedAt == null, User.AvatarUrlOf(t.ReporterId, t.Reporter.HasAvatar, t.Reporter.AvatarVersion))
                : null,
            withDescription
                ? t.FieldValues.Select(v => new TicketFieldValueDto(v.FieldId, v.OptionId != null ? v.OptionId.ToString()! : v.Value!)).ToList()
                : null));

    /// <summary>
    /// A comment or file added or removed (#88): the card's counts changed, so everyone watching the board
    /// gets it again. Best effort, never throws: the change is already saved, so failing the request would
    /// invite a retry (a second comment), and a reload shows the counts anyway.
    /// </summary>
    public async Task CardChangedAsync(Guid boardId, Guid ticketId, CancellationToken ct)
    {
        try
        {
            var card = await Project(db.Tickets.AsNoTracking().Where(t => t.Id == ticketId && t.BoardId == boardId), withDescription: false)
                .SingleOrDefaultAsync(ct);
            if (card is not null)
                await events.TicketChangedAsync(card, ct);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Sending the card of ticket {TicketId} again failed", ticketId);
        }
    }

    /// <summary>After a saved change: the ticket for the caller, and its card for everyone watching the board live (#35).</summary>
    private async Task<TicketDto> ChangedAsync(Guid boardId, Guid ticketId, CancellationToken ct)
    {
        var ticket = await ReadAsync(boardId, ticketId, ct);
        await events.TicketChangedAsync(ticket with { Description = null, Watchers = null, Reporter = null, Fields = null }, ct);
        return ticket;
    }

    private async Task<TicketDto> ReadAsync(Guid boardId, Guid ticketId, CancellationToken ct) =>
        await ReadOneAsync(db.Tickets.Where(t => t.Id == ticketId && t.BoardId == boardId), ct);

    /// <summary>
    /// One query per collection: in a single one every row carries the description, and there would be a row for each
    /// combination of assignee, label, watcher and custom field.
    /// </summary>
    private async Task<TicketDto> ReadOneAsync(IQueryable<Ticket> one, CancellationToken ct) =>
        await Project(one.AsNoTracking()).AsSplitQuery().SingleOrDefaultAsync(ct) ?? throw NotFound();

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

    private TicketActivity Log(Guid boardId, Guid ticketId, TicketActivityType type, string? oldValue, string? newValue, DateTimeOffset now, string? fieldName = null,
        Guid? oldPersonId = null, Guid? newPersonId = null)
    {
        var row = new TicketActivity
        {
            Id = Guid.NewGuid(), Step = _step++, TicketId = ticketId, BoardId = boardId, ActorId = currentUser.UserId!.Value, Type = type,
            OldValue = oldValue, NewValue = newValue, OldPersonId = oldPersonId, NewPersonId = newPersonId, FieldName = fieldName, CreatedAt = now,
        };
        db.TicketActivity.Add(row);
        return row;
    }

    /// <summary>
    /// Autosave sends the description every few seconds while someone types. One row per spell: when this
    /// ticket's latest activity is the same person's description change from the last
    /// <see cref="DescriptionSpell"/>, that row moves to now instead of a new one being added.
    /// </summary>
    private async Task LogDescriptionChangeAsync(Guid boardId, Guid ticketId, DateTimeOffset now, CancellationToken ct)
    {
        var last = await db.TicketActivity.Where(a => a.TicketId == ticketId)
            .OrderByDescending(a => a.CreatedAt).ThenByDescending(a => a.Step).FirstOrDefaultAsync(ct);
        if (last is { Type: TicketActivityType.DescriptionChanged } && last.ActorId == currentUser.UserId
            && now - last.CreatedAt < DescriptionSpell)
        {
            last.CreatedAt = now;
            last.Step = _step++;
        }
        else
        {
            Log(boardId, ticketId, TicketActivityType.DescriptionChanged, null, null, now);
        }
    }

    private static readonly TimeSpan DescriptionSpell = TimeSpan.FromMinutes(10);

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
