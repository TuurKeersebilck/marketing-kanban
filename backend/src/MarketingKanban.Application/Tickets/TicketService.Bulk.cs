using MarketingKanban.Application.Abstractions;
using MarketingKanban.Application.Notifications;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;
using MarketingKanban.Domain.Exceptions;
using Microsoft.EntityFrameworkCore;

namespace MarketingKanban.Application.Tickets;

/// <summary>One change to several tickets at once (#257). Restore is the Undo of Archive: every ticket back where it was.</summary>
public enum BulkAction
{
    Move,
    Assign,
    Unassign,
    AddLabel,
    RemoveLabel,
    SetPriority,
    SetDueDate,
    Archive,
    Restore,
}

/// <summary>Which of the others counts follows from the action. No priority or due date: take it off.</summary>
public sealed record BulkChange(BulkAction Action, Guid? ColumnId = null, Guid? UserId = null, Guid? LabelId = null,
    TicketPriority? Priority = null, DateOnly? DueDate = null);

/// <summary>Where a ticket was before it was moved: between these two, like <see cref="TicketService.MoveAsync"/>.</summary>
public sealed record MovedFrom(Guid TicketId, Guid ColumnId, Guid? BeforeId, Guid? AfterId);

/// <param name="Changed">As the board list shows them, in board order.</param>
/// <param name="Unchanged">How many already were like that.</param>
/// <param name="Skipped">How many were archived or deleted meanwhile (or, for an Undo, moved on).</param>
public sealed record BulkResultDto(IReadOnlyList<TicketDto> Changed, int Unchanged, int Skipped);

public sealed partial class TicketService
{
    /// <summary>More is refused: everything happens under the board lock, which others wait for.</summary>
    public const int MaxBulk = 100;

    /// <summary>Up to this many changed tickets go to live boards one by one; with more a reload is less work for them.</summary>
    private const int MaxBulkCards = 10;

    private sealed record BulkTicket(Guid Id, Guid ColumnId, bool IsArchived, TicketPriority? Priority, DateOnly? DueDate);

    /// <summary>
    /// The same change to several tickets (business-rules#Several tickets at once, #257), all or nothing, as if each was
    /// changed by hand: its own activity and notifications. Tickets archived or deleted meanwhile are skipped and counted;
    /// one of another board refuses the whole request.
    /// </summary>
    public async Task<BulkResultDto> ChangeManyAsync(Guid boardId, IReadOnlyCollection<Guid> ticketIds, BulkChange change, CancellationToken ct)
    {
        await access.RequireAsync(Permission.TicketEdit, boardId, ct);
        var ids = ValidBulk(ticketIds);
        EnsureDefined(change.Priority);

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LockBoardAsync(boardId, ct);
        var tickets = await LockTicketsAsync(boardId, ids, ct);
        var undo = change.Action == BulkAction.Restore;
        // An Undo of archive is for archived tickets; one that is back already is fine as it is.
        var usable = undo ? tickets : tickets.Where(t => !t.IsArchived).ToList();
        var now = time.GetUtcNow();
        var rebalanced = false;
        var changed = change.Action switch
        {
            BulkAction.Move => await MoveManyAsync(),
            BulkAction.Assign => await AssignManyAsync(Needed(change.UserId, "userId")),
            BulkAction.Unassign => await UnassignManyAsync(Needed(change.UserId, "userId")),
            BulkAction.AddLabel => await LabelManyAsync(Needed(change.LabelId, "labelId"), add: true),
            BulkAction.RemoveLabel => await LabelManyAsync(Needed(change.LabelId, "labelId"), add: false),
            BulkAction.SetPriority => await PriorityManyAsync(),
            BulkAction.SetDueDate => await DueDateManyAsync(),
            BulkAction.Archive => await ArchiveManyAsync(archived: true),
            BulkAction.Restore => await ArchiveManyAsync(archived: false),
            _ => throw Invalid("action", "There is no such action."),
        };
        return await FinishBulkAsync(tx, boardId, changed, usable.Count - changed.Count, ids.Count - usable.Count, rebalanced, now, ct);

        async Task<List<Guid>> MoveManyAsync()
        {
            var columns = await ColumnsAsync(boardId, ct);
            var columnId = Needed(change.ColumnId, "columnId");
            var to = columns.SingleOrDefault(c => c.Id == columnId) ?? throw ColumnNotFound();
            var moving = usable.Where(t => t.ColumnId != to.Id).ToList();
            var others = await InOrderAsync(to.Id, except: Guid.Empty, ct);
            foreach (var t in moving)
            {
                // At the bottom, in the order they had on the board.
                (var position, others, var again) = await PlaceInAsync(to.Id, others, others.Count, t.Id, ct);
                rebalanced |= again;
                await PutInColumnAsync(boardId, t.Id, columns.Single(c => c.Id == t.ColumnId), to, position, now, ct);
            }
            return moving.Select(t => t.Id).ToList();
        }

        async Task<List<Guid>> AssignManyAsync(Guid userId)
        {
            var name = await AssignableNameAsync(boardId, userId, ct);
            var has = await db.TicketAssignees.Where(a => a.UserId == userId && ids.Contains(a.TicketId)).Select(a => a.TicketId).ToListAsync(ct);
            var todo = usable.Select(t => t.Id).Except(has).ToList();
            foreach (var id in todo)
                await AddAssigneeAsync(boardId, id, userId, name, now, ct);
            return todo;
        }

        async Task<List<Guid>> UnassignManyAsync(Guid userId)
        {
            var has = await db.TicketAssignees.Where(a => a.UserId == userId && ids.Contains(a.TicketId))
                .Select(a => new { a.TicketId, a.User.DisplayName }).ToDictionaryAsync(a => a.TicketId, a => a.DisplayName, ct);
            var todo = usable.Where(t => has.ContainsKey(t.Id)).Select(t => t.Id).ToList();
            await db.TicketAssignees.Where(a => a.UserId == userId && todo.Contains(a.TicketId)).ExecuteDeleteAsync(ct);
            foreach (var id in todo)
                Log(boardId, id, TicketActivityType.AssigneeRemoved, has[id], null, now, oldPersonId: userId);
            return todo;
        }

        async Task<List<Guid>> LabelManyAsync(Guid labelId, bool add)
        {
            var name = await db.Labels.Where(l => l.Id == labelId && l.BoardId == boardId).Select(l => l.Name).SingleOrDefaultAsync(ct)
                ?? throw LabelNotFound();
            var has = await db.TicketLabels.Where(l => l.LabelId == labelId && ids.Contains(l.TicketId)).Select(l => l.TicketId).ToListAsync(ct);
            var todo = usable.Select(t => t.Id).Where(id => has.Contains(id) != add).ToList();
            if (!add)
                await db.TicketLabels.Where(l => l.LabelId == labelId && todo.Contains(l.TicketId)).ExecuteDeleteAsync(ct);
            foreach (var id in todo)
            {
                if (add)
                    db.TicketLabels.Add(new TicketLabel { TicketId = id, LabelId = labelId });
                Log(boardId, id, add ? TicketActivityType.LabelAdded : TicketActivityType.LabelRemoved, add ? null : name, add ? name : null, now);
            }
            return todo;
        }

        async Task<List<Guid>> PriorityManyAsync()
        {
            var todo = usable.Where(t => t.Priority != change.Priority).ToList();
            var those = todo.Select(t => t.Id).ToList();
            await db.Tickets.Where(t => those.Contains(t.Id)).ExecuteUpdateAsync(s => s.SetProperty(t => t.Priority, change.Priority), ct);
            foreach (var t in todo)
                Log(boardId, t.Id, TicketActivityType.PriorityChanged, t.Priority?.ToString(), change.Priority?.ToString(), now);
            return those;
        }

        async Task<List<Guid>> DueDateManyAsync()
        {
            var todo = usable.Where(t => t.DueDate != change.DueDate).ToList();
            var those = todo.Select(t => t.Id).ToList();
            await db.Tickets.Where(t => those.Contains(t.Id)).ExecuteUpdateAsync(s => s.SetProperty(t => t.DueDate, change.DueDate), ct);
            foreach (var t in todo)
            {
                Log(boardId, t.Id, TicketActivityType.DueDateChanged, Text(t.DueDate), Text(change.DueDate), now);
                await notifier.QueueAsync(t.Id, NotificationEvent.DueDateChanged, TicketNotifier.DueDateText(t.DueDate, change.DueDate), ct);
            }
            return those;
        }

        async Task<List<Guid>> ArchiveManyAsync(bool archived)
        {
            var those = usable.Where(t => t.IsArchived != archived).Select(t => t.Id).ToList();
            await db.Tickets.Where(t => those.Contains(t.Id)).ExecuteUpdateAsync(s => s.SetProperty(t => t.IsArchived, archived)
                .SetProperty(t => t.ArchivedAt, archived ? now : null)
                .SetProperty(t => t.RestoredAt, t => archived ? t.RestoredAt : now), ct);
            foreach (var id in those)
                Log(boardId, id, archived ? TicketActivityType.Archived : TicketActivityType.Restored, null, null, now);
            return those;
        }
    }

    /// <summary>
    /// The Undo of a move of several tickets: each back between the neighbours it had, in the order given (that of the
    /// board then, so a neighbour that moved along is back first). One that isn't in <paramref name="columnId"/> any more,
    /// where the move put it, was moved on by someone and stays.
    /// </summary>
    public async Task<BulkResultDto> MoveManyBackAsync(Guid boardId, Guid columnId, IReadOnlyList<MovedFrom> tickets, CancellationToken ct)
    {
        await access.RequireAsync(Permission.TicketEdit, boardId, ct);
        if (tickets.Any(t => t is null)) // JSON can hold them, whatever the type says
            throw Invalid("tickets", "An entry is empty.");
        var ids = ValidBulk(tickets.Select(t => t.TicketId).ToList());

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LockBoardAsync(boardId, ct);
        var there = (await LockTicketsAsync(boardId, ids, ct)).Where(t => !t.IsArchived && t.ColumnId == columnId).Select(t => t.Id).ToHashSet();
        var columns = await ColumnsAsync(boardId, ct);
        var from = columns.SingleOrDefault(c => c.Id == columnId) ?? throw ColumnNotFound();
        var now = time.GetUtcNow();
        var rebalanced = false;
        var inOrder = new Dictionary<Guid, List<Placed>>();
        var changed = new List<Guid>();
        foreach (var t in NextToWhatIsThere(tickets, t => there.Contains(t.TicketId) && t.ColumnId != columnId))
        {
            var to = columns.SingleOrDefault(c => c.Id == t.ColumnId) ?? throw ColumnNotFound();
            var others = inOrder.TryGetValue(to.Id, out var known) ? known : await InOrderAsync(to.Id, except: Guid.Empty, ct);
            (var position, inOrder[to.Id], var again) = await PlaceInAsync(to.Id, others, SlotOf(others, t.BeforeId, t.AfterId), t.TicketId, ct);
            rebalanced |= again;
            await PutInColumnAsync(boardId, t.TicketId, from, to, position, now, ct);
            changed.Add(t.TicketId);
        }
        return await FinishBulkAsync(tx, boardId, changed, 0, ids.Count - changed.Count, rebalanced, now, ct);
    }

    /// <summary>
    /// Those that go back, each with the nearest neighbours that will be there: above it one that stayed or went back just
    /// before it, below it one that stayed. The neighbour it had can be one that isn't going back.
    /// </summary>
    private static List<MovedFrom> NextToWhatIsThere(IReadOnlyList<MovedFrom> tickets, Func<MovedFrom, bool> goesBack)
    {
        var all = tickets.DistinctBy(t => t.TicketId).ToList();
        // Each only looks at those before (or after) it, so neighbours that point at each other can't go round in circles.
        var above = new Dictionary<Guid, Guid?>();
        foreach (var t in all.Where(t => !goesBack(t)))
            above[t.TicketId] = Nearest(above, t.BeforeId);
        var below = new Dictionary<Guid, Guid?>();
        foreach (var t in all.AsEnumerable().Reverse())
            below[t.TicketId] = Nearest(below, t.AfterId);
        // Nobody below stayed: the ticket that was there still says whether this one was at the top.
        return all.Where(goesBack).Select(t => t with { BeforeId = Nearest(above, t.BeforeId), AfterId = below[t.TicketId] ?? t.AfterId }).ToList();

        static Guid? Nearest(Dictionary<Guid, Guid?> known, Guid? id) => id is { } i && known.TryGetValue(i, out var next) ? next : id;
    }

    /// <summary><see cref="PlaceAsync"/> for one of several tickets: the list with it in, to place the next one.</summary>
    private async Task<(string Position, List<Placed> Others, bool Rebalanced)> PlaceInAsync(Guid columnId, List<Placed> others, int slot, Guid ticketId, CancellationToken ct)
    {
        var (position, rebalanced) = await PlaceAsync(others, slot, ticketId, ct);
        if (rebalanced)
            others = await InOrderAsync(columnId, except: ticketId, ct); // the same order, with new keys
        others.Insert(slot, new Placed(ticketId, position));
        return (position, others, rebalanced);
    }

    private static List<Guid> ValidBulk(IReadOnlyCollection<Guid> ticketIds)
    {
        var ids = ticketIds.Distinct().ToList();
        return ids.Count is > 0 and <= MaxBulk ? ids : throw Invalid("ticketIds", $"Choose 1 to {MaxBulk} tickets.");
    }

    private static Guid Needed(Guid? id, string field) => id ?? throw Invalid(field, "This field is required.");

    private static ValidationException Invalid(string field, string message) =>
        new("VALIDATION_FAILED", "Some fields are invalid.", new Dictionary<string, string[]> { [field] = [message] });

    /// <summary>
    /// The tickets of this board among <paramref name="ids"/>, in board order, and until the end of the transaction nobody
    /// else changes them: saving a field and archiving don't take the board lock. Deleted ones aren't in it; one of another
    /// board is "not found" for all.
    /// </summary>
    private async Task<List<BulkTicket>> LockTicketsAsync(Guid boardId, List<Guid> ids, CancellationToken ct)
    {
        if (await db.Tickets.WithDeleted().AnyAsync(t => ids.Contains(t.Id) && t.BoardId != boardId, ct))
            throw NotFound();
        var array = ids.ToArray();
        await db.Database.SqlQuery<Guid>(
            $"""SELECT "Id" AS "Value" FROM "Tickets" WHERE "BoardId" = {boardId} AND "Id" = ANY({array}) ORDER BY "Id" FOR NO KEY UPDATE""").ToListAsync(ct);
        return await db.Tickets.AsNoTracking().Where(t => t.BoardId == boardId && ids.Contains(t.Id))
            .OrderBy(t => t.Column.Position).ThenBy(t => t.Position).ThenBy(t => t.Number)
            .Select(t => new BulkTicket(t.Id, t.ColumnId, t.IsArchived, t.Priority, t.DueDate)).ToListAsync(ct);
    }

    private async Task<BulkResultDto> FinishBulkAsync(Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction tx, Guid boardId,
        List<Guid> changed, int unchanged, int skipped, bool rebalanced, DateTimeOffset now, CancellationToken ct)
    {
        if (changed.Count > 0)
            await db.Tickets.Where(t => changed.Contains(t.Id)).ExecuteUpdateAsync(s => s.SetProperty(t => t.UpdatedAt, now), ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        var cards = await Project(db.Tickets.AsNoTracking().Where(t => changed.Contains(t.Id) && t.BoardId == boardId)
            .OrderBy(t => t.Column.Position).ThenBy(t => t.Position).ThenBy(t => t.Number), withDescription: false).AsSplitQuery().ToListAsync(ct);
        if (rebalanced || cards.Count > MaxBulkCards)
            await events.BoardChangedAsync(boardId, ct);
        else
            foreach (var card in cards)
                await events.TicketChangedAsync(card, ct);
        return new BulkResultDto(cards, unchanged, skipped);
    }
}
