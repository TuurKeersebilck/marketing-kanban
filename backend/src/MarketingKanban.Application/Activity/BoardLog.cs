using MarketingKanban.Application.Abstractions;
using MarketingKanban.Domain.Entities;

namespace MarketingKanban.Application.Activity;

/// <summary>
/// Writes down changes to a board itself (#232), as the caller. The rows are saved with the caller's own changes, so a
/// change and its row always go together. Only what really changed: saving a form as it was logs nothing.
/// </summary>
public sealed class BoardLog(IAppDbContext db, ICurrentUser currentUser, TimeProvider time)
{
    private int _step;

    /// <param name="personId">Whose name <paramref name="name"/> is. The other two: whose names are in the values. Always with
    /// the name, or erasing that person leaves it here (#240).</param>
    /// <param name="actorId">Only when it isn't the caller: someone accepting an invitation isn't signed in yet.</param>
    public BoardActivity Add(Guid boardId, BoardSubject subject, BoardAction action, string name, string? oldValue = null, string? newValue = null,
        BoardDetail? detail = null, int? ticketNumber = null, Guid? actorId = null,
        Guid? personId = null, IReadOnlyList<Guid>? oldPeople = null, IReadOnlyList<Guid>? newPeople = null)
    {
        var row = new BoardActivity
        {
            Id = Guid.NewGuid(), Step = _step++, BoardId = boardId, ActorId = actorId ?? currentUser.UserId, Subject = subject, Action = action,
            Detail = detail, Name = name, TicketNumber = ticketNumber, OldValue = oldValue, NewValue = newValue, CreatedAt = time.GetUtcNow(),
            PersonId = personId, OldPeople = [.. oldPeople ?? []], NewPeople = [.. newPeople ?? []],
        };
        db.BoardActivity.Add(row);
        return row;
    }

    /// <summary>Nothing when old and new are the same.</summary>
    public void Renamed(Guid boardId, BoardSubject subject, string oldName, string newName)
    {
        if (oldName != newName)
            Add(boardId, subject, BoardAction.Renamed, newName, oldName, newName);
    }

    /// <summary>Nothing when old and new are the same.</summary>
    public void Changed(Guid boardId, BoardSubject subject, string name, BoardDetail detail, string? oldValue, string? newValue,
        Guid? personId = null, IReadOnlyList<Guid>? oldPeople = null, IReadOnlyList<Guid>? newPeople = null)
    {
        if (oldValue != newValue)
            Add(boardId, subject, BoardAction.Changed, name, oldValue, newValue, detail, personId: personId, oldPeople: oldPeople, newPeople: newPeople);
    }

    /// <summary>
    /// Something of the board itself (not on a ticket) was deleted: in the log, and for 30 days among what can be restored
    /// (#231).
    /// </summary>
    public void Deleted(DeletedKind kind, Guid boardId, Guid itemId, string name, DateTimeOffset now)
    {
        var row = Add(boardId, SubjectOf(kind), BoardAction.Deleted, name);
        db.Deletions.Record(kind, boardId, itemId, name, currentUser.UserId!.Value, now, row.Id);
    }

    public static BoardSubject SubjectOf(DeletedKind kind) => kind switch
    {
        DeletedKind.Ticket => BoardSubject.Ticket,
        DeletedKind.Comment => BoardSubject.Comment,
        DeletedKind.Attachment => BoardSubject.Attachment,
        DeletedKind.Label => BoardSubject.Label,
        DeletedKind.Field => BoardSubject.Field,
        DeletedKind.RecurringTicket => BoardSubject.RecurringTicket,
        DeletedKind.Template => BoardSubject.Template,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };
}
