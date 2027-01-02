using MarketingKanban.Application.Abstractions;
using MarketingKanban.Application.Authorization;
using MarketingKanban.Application.Deletions;
using MarketingKanban.Application.Tickets;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace MarketingKanban.Application.Activity;

/// <summary>The kinds of change someone can look for in the Activity page.</summary>
public enum ActivityKind
{
    /// <summary>Everything on a ticket except its comments and files.</summary>
    Tickets,
    Comments,
    Files,
    Columns,
    Labels,
    Fields,
    Templates,
    RecurringTickets,
    Members,
    Settings,
}

/// <param name="Automation">What the app did itself; not together with <paramref name="PersonId"/>.</param>
/// <param name="Ticket">The number in its key.</param>
public sealed record ActivityFilter(Guid? PersonId = null, bool Automation = false, int? Ticket = null, ActivityKind? Kind = null);

/// <summary>The last line shown: the next page is what comes before it.</summary>
public sealed record ActivityCursor(DateTimeOffset CreatedAt, int Step, Guid Id);

/// <param name="Title">Null for a ticket that was deleted for good.</param>
/// <param name="IsDeleted">Deleted, for good or not: there is nothing to open.</param>
public sealed record ActivityTicketDto(string Key, string? Title, bool IsDeleted);

/// <summary>
/// One line of the Activity page: a change to a ticket (<paramref name="TicketChange"/>) or to the board itself
/// (<paramref name="Subject"/>, <paramref name="Action"/>, <paramref name="Detail"/>, <paramref name="Name"/>).
/// </summary>
/// <param name="Actor">Null: the app itself.</param>
/// <param name="Deletion">For a line that says something was deleted, while it can still be restored.</param>
public sealed record ActivityDto(
    Guid Id, int Step, DateTimeOffset CreatedAt, UserRefDto? Actor, string? OldValue, string? NewValue,
    TicketActivityType? TicketChange, string? FieldName, ActivityTicketDto? Ticket,
    BoardSubject? Subject, BoardAction? Action, BoardDetail? Detail, string? Name,
    DeletionDto? Deletion);

/// <summary>
/// The board's Activity page (business-rules#Activity, #232), for Board Admins: the history of its tickets and the changes to
/// the board itself, together, newest first. Only reading: undoing a deletion is <see cref="DeletionService"/>'s.
/// </summary>
public sealed class ActivityService(IAppDbContext db, IAccessService access, DeletionService deletions)
{
    public const int PageSize = 50;

    private static readonly TicketActivityType[] CommentTypes =
        [TicketActivityType.CommentAdded, TicketActivityType.CommentDeleted, TicketActivityType.CommentRestored];
    private static readonly TicketActivityType[] FileTypes =
        [TicketActivityType.AttachmentAdded, TicketActivityType.AttachmentRemoved, TicketActivityType.AttachmentRestored];

    public static ActivityKind KindOf(BoardSubject subject) => subject switch
    {
        BoardSubject.Board => ActivityKind.Settings,
        BoardSubject.Column => ActivityKind.Columns,
        BoardSubject.Label => ActivityKind.Labels,
        BoardSubject.Field => ActivityKind.Fields,
        BoardSubject.Template => ActivityKind.Templates,
        BoardSubject.RecurringTicket => ActivityKind.RecurringTickets,
        BoardSubject.Member => ActivityKind.Members,
        BoardSubject.Ticket => ActivityKind.Tickets,
        BoardSubject.Comment => ActivityKind.Comments,
        BoardSubject.Attachment => ActivityKind.Files,
        _ => throw new ArgumentOutOfRangeException(nameof(subject), subject, null),
    };

    /// <summary>
    /// A page, newest first. Both tables give their own newest <see cref="PageSize"/>, each straight from an index, and the
    /// newest of those together are the page.
    /// </summary>
    public async Task<IReadOnlyList<ActivityDto>> ListAsync(Guid boardId, ActivityFilter filter, ActivityCursor? after, CancellationToken ct)
    {
        await access.RequireAsync(Permission.BoardManage, boardId, ct);
        if (after is not null)
            after = after with { CreatedAt = after.CreatedAt.ToUniversalTime() }; // Npgsql only takes UTC
        var prefix = await db.Boards.Where(b => b.Id == boardId).Select(b => b.Prefix).SingleAsync(ct);
        var page = (await TicketLinesAsync(boardId, prefix, filter, after, ct)).Concat(await BoardLinesAsync(boardId, prefix, filter, after, ct))
            .OrderByDescending(a => a.CreatedAt).ThenByDescending(a => a.Step).ThenByDescending(a => a.Id).Take(PageSize).ToList();

        var deleted = page.Where(a => a.Action == BoardAction.Deleted
            || a.TicketChange is TicketActivityType.Deleted or TicketActivityType.CommentDeleted or TicketActivityType.AttachmentRemoved).Select(a => a.Id).ToList();
        if (deleted.Count == 0)
            return page;
        var restorable = await deletions.OfActivityAsync(boardId, deleted, ct);
        return page.Select(a => restorable.TryGetValue(a.Id, out var deletion) ? a with { Deletion = deletion } : a).ToList();
    }

    /// <summary>Everyone who did something on this board, also people who left it since: for the filter. Nobody who was erased (#240).</summary>
    public async Task<IReadOnlyList<UserRefDto>> PeopleAsync(Guid boardId, CancellationToken ct)
    {
        await access.RequireAsync(Permission.BoardManage, boardId, ct);
        // The first line of each person, not Any(): for that Postgres reads the whole table, once for everyone who did nothing here.
        return await db.Users.AsNoTracking().Where(u => u.ErasedAt == null)
            .Where(u => db.TicketActivity.Where(a => a.BoardId == boardId && a.ActorId == u.Id).OrderBy(a => a.CreatedAt).Select(a => (Guid?)a.Id).FirstOrDefault() != null
                || db.BoardActivity.Where(a => a.BoardId == boardId && a.ActorId == u.Id).OrderBy(a => a.CreatedAt).Select(a => (Guid?)a.Id).FirstOrDefault() != null)
            .OrderBy(u => u.DisplayName).ThenBy(u => u.Id)
            .Select(u => new UserRefDto(u.Id, u.DisplayName, User.AvatarUrlOf(u.Id, u.HasAvatar, u.AvatarVersion)))
            .ToListAsync(ct);
    }

    private async Task<List<ActivityDto>> TicketLinesAsync(Guid boardId, string prefix, ActivityFilter filter, ActivityCursor? after, CancellationToken ct)
    {
        var lines = db.TicketActivity.AsNoTracking().Where(a => a.BoardId == boardId);
        if (filter.Ticket is { } number)
        {
            // Everything that happened to it, also what followed from a change to the board.
            var ticketId = await db.Tickets.WithDeleted().Where(t => t.BoardId == boardId && t.Number == number).Select(t => (Guid?)t.Id).SingleOrDefaultAsync(ct);
            if (ticketId is null)
                return [];
            lines = lines.Where(a => a.TicketId == ticketId);
        }
        else
        {
            lines = lines.Where(a => !a.FromBoardChange);
        }
        switch (filter.Kind)
        {
            case null:
                break;
            case ActivityKind.Tickets:
                lines = lines.Where(a => !CommentTypes.Contains(a.Type) && !FileTypes.Contains(a.Type));
                break;
            case ActivityKind.Comments:
                lines = lines.Where(a => CommentTypes.Contains(a.Type));
                break;
            case ActivityKind.Files:
                lines = lines.Where(a => FileTypes.Contains(a.Type));
                break;
            default:
                return [];
        }
        if (filter.Automation)
            lines = lines.Where(a => a.ActorId == null);
        else if (filter.PersonId is { } person)
            lines = lines.Where(a => a.ActorId == person);
        // The first half looks double, but it is what lets the index start at the right line.
        if (after is not null)
            lines = lines.Where(a => a.CreatedAt <= after.CreatedAt
                && (a.CreatedAt < after.CreatedAt || a.Step < after.Step || (a.Step == after.Step && a.Id.CompareTo(after.Id) < 0)));

        var rows = await lines.OrderByDescending(a => a.CreatedAt).ThenByDescending(a => a.Step).ThenByDescending(a => a.Id).Take(PageSize)
            .WithDeleted()
            .Select(a => new
            {
                a.Id, a.Step, a.CreatedAt, a.Type, a.OldValue, a.NewValue, a.FieldName, a.Ticket.Number, a.Ticket.Title, a.Ticket.DeletedAt,
                Actor = a.Actor == null ? null : new UserRefDto(a.Actor.Id, a.Actor.DisplayName, User.AvatarUrlOf(a.Actor.Id, a.Actor.HasAvatar, a.Actor.AvatarVersion)),
            })
            .ToListAsync(ct);
        return rows.Select(a => new ActivityDto(a.Id, a.Step, a.CreatedAt, a.Actor, a.OldValue, a.NewValue, a.Type, a.FieldName,
            new ActivityTicketDto(Ticket.FormatKey(prefix, a.Number), a.Title, a.DeletedAt != null), null, null, null, null, null)).ToList();
    }

    private async Task<List<ActivityDto>> BoardLinesAsync(Guid boardId, string prefix, ActivityFilter filter, ActivityCursor? after, CancellationToken ct)
    {
        var lines = db.BoardActivity.AsNoTracking().Where(a => a.BoardId == boardId);
        if (filter.Ticket is { } number)
            lines = lines.Where(a => a.TicketNumber == number);
        if (filter.Kind is { } kind)
        {
            var subjects = Enum.GetValues<BoardSubject>().Where(s => KindOf(s) == kind).ToList();
            lines = lines.Where(a => subjects.Contains(a.Subject));
        }
        if (filter.Automation)
            lines = lines.Where(a => a.ActorId == null);
        else if (filter.PersonId is { } person)
            lines = lines.Where(a => a.ActorId == person);
        if (after is not null)
            lines = lines.Where(a => a.CreatedAt <= after.CreatedAt
                && (a.CreatedAt < after.CreatedAt || a.Step < after.Step || (a.Step == after.Step && a.Id.CompareTo(after.Id) < 0)));

        var rows = await lines.OrderByDescending(a => a.CreatedAt).ThenByDescending(a => a.Step).ThenByDescending(a => a.Id).Take(PageSize)
            .Select(a => new
            {
                Line = a,
                Actor = a.Actor == null ? null : new UserRefDto(a.Actor.Id, a.Actor.DisplayName, User.AvatarUrlOf(a.Actor.Id, a.Actor.HasAvatar, a.Actor.AvatarVersion)),
            })
            .ToListAsync(ct);
        // Of a comment or file that was deleted for good the ticket is usually still there.
        var numbers = rows.Where(r => r.Line.TicketNumber != null).Select(r => r.Line.TicketNumber!.Value).Distinct().ToList();
        var tickets = numbers.Count == 0 ? [] : await db.Tickets.AsNoTracking().WithDeleted().Where(t => t.BoardId == boardId && numbers.Contains(t.Number))
            .Select(t => new { t.Number, t.Title, IsDeleted = t.DeletedAt != null }).ToDictionaryAsync(t => t.Number, ct);
        return rows.Select(r => new ActivityDto(r.Line.Id, r.Line.Step, r.Line.CreatedAt, r.Actor, r.Line.OldValue, r.Line.NewValue, null, null,
            r.Line.TicketNumber is not { } n ? null
                : tickets.TryGetValue(n, out var ticket) ? new ActivityTicketDto(Ticket.FormatKey(prefix, n), ticket.Title, ticket.IsDeleted)
                : new ActivityTicketDto(Ticket.FormatKey(prefix, n), null, true),
            r.Line.Subject, r.Line.Action, r.Line.Detail, r.Line.Name, null)).ToList();
    }
}
