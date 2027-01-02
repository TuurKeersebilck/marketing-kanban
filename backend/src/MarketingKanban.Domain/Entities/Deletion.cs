namespace MarketingKanban.Domain.Entities;

/// <summary>
/// Deleting it on a board only sets <see cref="DeletedAt"/> (#231). Every query leaves it out through a named query filter
/// (DeletedFilter in Infrastructure); the few that need it ask for it with <c>WithDeleted()</c>.
/// </summary>
public interface IDeletable
{
    Guid Id { get; }
    /// <summary>Null: not deleted.</summary>
    DateTimeOffset? DeletedAt { get; set; }
}

/// <summary>What can be deleted on a board and put back.</summary>
public enum DeletedKind
{
    Ticket,
    Comment,
    Attachment,
    Label,
    Field,
    RecurringTicket,
    Template,
}

/// <summary>
/// Something someone deleted on a board, for the Activity page (business-rules#Deleted things). A Board Admin can restore it
/// for <see cref="KeepFor"/>; then the cleanup deletes it for good. This row goes when either happens.
/// </summary>
public class Deletion
{
    public static readonly TimeSpan KeepFor = TimeSpan.FromDays(30);

    /// <summary>A file name is the longest.</summary>
    public const int MaxNameLength = Attachment.MaxFileNameLength;

    public Guid Id { get; set; }
    public Guid BoardId { get; set; }
    public DeletedKind Kind { get; set; }
    /// <summary>The ticket, comment, label, ... No foreign key: each kind has a table of its own.</summary>
    public Guid ItemId { get; set; }
    /// <summary>The ticket itself, or the one a comment or file was on. When that goes for good, this row goes too.</summary>
    public Guid? TicketId { get; set; }
    /// <summary>What it was called; for a comment, the start of its text.</summary>
    public string Name { get; set; } = "";
    /// <summary>Who wrote the comment: a Board Admin can delete someone else's.</summary>
    public Guid? AuthorId { get; set; }
    public Guid DeletedById { get; set; }
    /// <summary>
    /// The line that says so in the Activity page, so it can offer Restore there: a <see cref="TicketActivity"/>, or a
    /// <see cref="BoardActivity"/>. No foreign key: two tables.
    /// </summary>
    public Guid ActivityId { get; set; }
    public DateTimeOffset DeletedAt { get; set; }

    public Board Board { get; set; } = null!;
    public Ticket? Ticket { get; set; }
    public User? Author { get; set; }
    public User DeletedBy { get; set; } = null!;
}
