namespace MarketingKanban.Domain.Entities;

/// <summary>What a change to a board was about.</summary>
public enum BoardSubject
{
    /// <summary>The board and its settings.</summary>
    Board,
    Column,
    Label,
    Field,
    Template,
    RecurringTicket,
    Member,
    /// <summary>Only when it is deleted for good: its own history is gone then. So are the next two.</summary>
    Ticket,
    Comment,
    Attachment,
}

public enum BoardAction
{
    /// <summary>New value: a column's category, a label's colour, a field's type, a member's role.</summary>
    Added,
    /// <summary>Old and new name.</summary>
    Renamed,
    /// <summary>What changed is in <see cref="BoardActivity.Detail"/>.</summary>
    Changed,
    /// <summary>A column: old and new value are the column it comes after. Ticket fields: their names in the old and the new order.</summary>
    Moved,
    Archived,
    /// <summary>Out of the archive. (Restored is after it was deleted.)</summary>
    Unarchived,
    Paused,
    Resumed,
    /// <summary>A ticket field, on this board's tickets.</summary>
    Hidden,
    Shown,
    /// <summary>Accepted an invitation. New value: the role; old value: who invited them.</summary>
    Joined,
    /// <summary>A member who took themselves off the board. Old value: the role.</summary>
    Left,
    /// <summary>For a member: taken off the board by someone else.</summary>
    Deleted,
    Restored,
    /// <summary>By a Board Admin, or by the cleanup (no actor). Old value: who had deleted it, when that was someone else.</summary>
    DeletedForGood,
    /// <summary>The board, instead of Added: made from another tool's export (#255). New value: how many tickets.</summary>
    Imported,
}

/// <summary>What changed, for <see cref="BoardAction.Changed"/>.</summary>
public enum BoardDetail
{
    Prefix,
    /// <summary>In days; null is off.</summary>
    AutoArchive,
    Category,
    Color,
    /// <summary>A dropdown's option. Only a new value: added; only an old one: removed; both: renamed.</summary>
    Option,
    /// <summary>A template's text. No values, like a ticket's description.</summary>
    Text,
    Role,
    /// <summary>The rule as JSON (<c>RecurrenceRule</c> as the API returns it): the app puts it in words.</summary>
    Schedule,
    StartDate,
    Column,
    Priority,
    /// <summary>No values.</summary>
    Description,
    Assignees,
    Labels,
    /// <summary>The line under the board's name (#291), in full: the old one can be put back from here.</summary>
    Subtitle,
}

/// <summary>
/// One change to a board itself, for its Activity page (business-rules#Activity, #232), written in the same transaction as
/// the change. Changes to tickets are <see cref="TicketActivity"/>. Names and values are text as of that moment; null is
/// "none". Deleted with the board.
/// </summary>
public class BoardActivity
{
    public Guid Id { get; set; }

    /// <summary>Order within one change.</summary>
    public int Step { get; set; }

    public Guid BoardId { get; set; }
    /// <summary>Null: done by the app itself, shown as "Automation".</summary>
    public Guid? ActorId { get; set; }
    public BoardSubject Subject { get; set; }
    public BoardAction Action { get; set; }
    public BoardDetail? Detail { get; set; }
    /// <summary>What the column, label, person, ... is called (after a rename: the new name). Empty for a ticket, comment or file.</summary>
    public string Name { get; set; } = "";
    /// <summary>For a ticket, comment or file that was deleted for good: the ticket's number.</summary>
    public int? TicketNumber { get; set; }
    public string? OldValue { get; set; }
    public string? NewValue { get; set; }

    /// <summary>
    /// Whose name <see cref="Name"/> is, and whose names are in the old and the new value: to find them again when that
    /// person is erased (#240), also after they changed their name. Null and empty on lines from before #240 whose person
    /// wasn't clear. No foreign key: nothing is read through it.
    /// </summary>
    public Guid? PersonId { get; set; }
    public List<Guid> OldPeople { get; set; } = [];
    public List<Guid> NewPeople { get; set; } = [];
    public DateTimeOffset CreatedAt { get; set; }

    public Board Board { get; set; } = null!;
    public User? Actor { get; set; }
}
