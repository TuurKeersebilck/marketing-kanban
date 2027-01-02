namespace MarketingKanban.Domain.Entities;

/// <summary>
/// What happened to a ticket (business-rules#Activity). Each feature adds the types it records:
/// moves (#17), assignees (#19), labels (#20), description (#21), attachments (#22), comments (#25).
/// </summary>
public enum TicketActivityType
{
    Created,
    TitleChanged,
    DueDateChanged,
    PriorityChanged,
    Archived,
    Restored,
    /// <summary>Moved to another column: old and new value are the column names at the time.</summary>
    StatusChanged,
    /// <summary>New value: the assignee's display name at the time.</summary>
    AssigneeAdded,
    /// <summary>Old value: the assignee's display name at the time.</summary>
    AssigneeRemoved,
    /// <summary>New value: the label's name at the time.</summary>
    LabelAdded,
    /// <summary>Old value: the label's name at the time (also when the label itself was deleted).</summary>
    LabelRemoved,
    /// <summary>No values (HTML is too long to keep twice). One row per editing spell: see TicketService.</summary>
    DescriptionChanged,
    /// <summary>New value: the file name. Not for inline images of the description.</summary>
    AttachmentAdded,
    /// <summary>Old value: the file name.</summary>
    AttachmentRemoved,
    /// <summary>No values: the comment itself shows in the timeline.</summary>
    CommentAdded,
    /// <summary>Old value: the comment author's display name (someone else may have deleted it).</summary>
    CommentDeleted,
    /// <summary>Instead of Created, for tickets made by the generator (#31). New value: the template's title at the time. No actor.</summary>
    CreatedByRecurrence,
    /// <summary>Old and new value: the reporters' display names at the time (#194).</summary>
    ReporterChanged,
    /// <summary>A custom field (#197): its name is in <see cref="TicketActivity.FieldName"/>, the values as people read them.</summary>
    FieldChanged,
    /// <summary>Deleted, and shown again once it is restored (#231). No values.</summary>
    Deleted,
    /// <summary>Put back after it was deleted. New value: the column it is in now, none in the archive. (Restored is out of the archive.)</summary>
    RestoredFromDeleted,
    /// <summary>New value: the comment author's display name.</summary>
    CommentRestored,
    /// <summary>New value: the file name.</summary>
    AttachmentRestored,
    /// <summary>Instead of Created, for a duplicate (#258). New value: the key at the time of the ticket it was made from.</summary>
    CreatedAsCopy,
}

/// <summary>
/// One change to a ticket, written in the same transaction as the change. Old and new values are
/// stored as text (a title, an ISO date, a priority name); null means "none". Deleted with the ticket.
/// </summary>
public class TicketActivity
{
    public Guid Id { get; set; }

    /// <summary>Order within one change, whose rows share <see cref="CreatedAt"/> (title, then due date, then priority).</summary>
    public int Step { get; set; }

    public Guid TicketId { get; set; }
    /// <summary>The ticket's board, so the board's Activity page (#232) can read a page of it from an index.</summary>
    public Guid BoardId { get; set; }
    /// <summary>
    /// Follows from a change to the board: its label was deleted, someone left it. The Activity page shows that change once
    /// (<see cref="BoardActivity"/>) instead of a line for every ticket.
    /// </summary>
    public bool FromBoardChange { get; set; }
    /// <summary>Who did it; null for changes made by the app itself (recurrence, auto-archive), shown as "Automation".</summary>
    public Guid? ActorId { get; set; }
    public TicketActivityType Type { get; set; }
    public string? OldValue { get; set; }
    public string? NewValue { get; set; }

    /// <summary>
    /// Whose name the old and the new value are, for the types where they are one: to find it again when that person is
    /// erased (#240), also after they changed their name. Null on lines from before #240 whose person wasn't clear. No foreign
    /// key: nothing is read through it.
    /// </summary>
    public Guid? OldPersonId { get; set; }
    public Guid? NewPersonId { get; set; }
    /// <summary>For <see cref="TicketActivityType.FieldChanged"/>: the custom field's name at the time.</summary>
    public string? FieldName { get; set; }
    public DateTimeOffset CreatedAt { get; set; }

    public Ticket Ticket { get; set; } = null!;
    public User? Actor { get; set; }
}
