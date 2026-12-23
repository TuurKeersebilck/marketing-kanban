namespace MarketingKanban.Domain.Entities;

public enum TicketPriority
{
    Low,
    Medium,
    High,
    Urgent,
}

/// <summary>
/// A card on a board (business-rules#Tickets). The id is internal; people use the key
/// <c>PREFIX-001</c>, built from the board's prefix and <see cref="Number"/>.
/// </summary>
public class Ticket : IDeletable
{
    public const int MaxTitleLength = 200;

    /// <summary>Characters of sanitized HTML (images are links to attachments, never inline data).</summary>
    public const int MaxDescriptionLength = 100_000;

    public Guid Id { get; set; }
    public Guid BoardId { get; set; }
    public Guid ColumnId { get; set; }

    /// <summary>Per board, from the board's counter: only goes up, never reused (Board.TicketCounter).</summary>
    public int Number { get; set; }

    public string Title { get; set; } = "";

    /// <summary>Rich text (Tiptap HTML), sanitized on the server before it is stored (security#Rich text). Null: none.</summary>
    public string? Description { get; set; }

    /// <summary>
    /// The description's text without markup, for search (#33): set with every write of <see cref="Description"/>
    /// (IDescriptionSanitizer.PlainText). Never sent to clients.
    /// </summary>
    public string? DescriptionText { get; set; }

    /// <summary>
    /// Checklist items in the description, and how many are ticked (#88): for the card's "2/5" badge, so
    /// board lists don't need the description. Set with every write of <see cref="Description"/>.
    /// </summary>
    public int ChecklistTotal { get; set; }
    public int ChecklistDone { get; set; }

    /// <summary>A calendar date in the workspace timezone, no time.</summary>
    public DateOnly? DueDate { get; set; }

    /// <summary>Null: no priority.</summary>
    public TicketPriority? Priority { get; set; }

    /// <summary>Fractional index within the column (collation "C" in the database), computed by the server.</summary>
    public string Position { get; set; } = "";

    /// <summary>Hidden from the board and backlog, listed under Archived; keeps everything.</summary>
    public bool IsArchived { get; set; }

    /// <summary>When it was archived; null while active. Its own field: other changes move UpdatedAt.</summary>
    public DateTimeOffset? ArchivedAt { get; set; }

    /// <summary>Set when the ticket enters a Done column (or its column becomes Done), cleared when it leaves.</summary>
    public DateTimeOffset? CompletedAt { get; set; }

    /// <summary>When it was last restored from the archive: auto-archive counts its days from this too (#68).</summary>
    public DateTimeOffset? RestoredAt { get; set; }

    public Guid CreatedById { get; set; }

    /// <summary>Who asked for the work (#194): the creator until someone changes it. Stays when they leave the board.</summary>
    public Guid ReporterId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public DateTimeOffset? DeletedAt { get; set; }

    /// <summary>Optimistic concurrency token: PostgreSQL's xmin, changed by every write to the row.</summary>
    public uint Version { get; set; }

    public Board Board { get; set; } = null!;
    public Column Column { get; set; } = null!;
    public User CreatedBy { get; set; } = null!;
    public User Reporter { get; set; } = null!;
    public ICollection<TicketActivity> Activity { get; } = new List<TicketActivity>();
    public ICollection<TicketAssignee> Assignees { get; } = new List<TicketAssignee>();
    public ICollection<TicketLabel> Labels { get; } = new List<TicketLabel>();
    public ICollection<Attachment> Attachments { get; } = new List<Attachment>();
    public ICollection<Comment> Comments { get; } = new List<Comment>();
    public ICollection<TicketFieldValue> FieldValues { get; } = new List<TicketFieldValue>();
    public ICollection<TicketWatcher> Watchers { get; } = new List<TicketWatcher>();

    /// <summary><c>MKT-001</c>: at least three digits, more when needed (<c>MKT-1000</c>).</summary>
    public static string FormatKey(string prefix, int number) => $"{prefix}-{number:D3}";
}
