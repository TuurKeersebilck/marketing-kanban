namespace MarketingKanban.Domain.Entities;

/// <summary>The fixed palette (business-rules#Labels): the UI maps each to its own chip colours.</summary>
public enum LabelColor
{
    Gray,
    Red,
    Orange,
    Amber,
    Green,
    Teal,
    Blue,
    Indigo,
    Purple,
    Pink,
}

/// <summary>A board's label. Names are unique on the board, case-insensitive (through NormalizedName).</summary>
public class Label : IDeletable
{
    public const int MaxNameLength = 30;

    /// <summary>
    /// Labels per board (#92): everyone on a board may create them, and only Board Admins delete, so a cap
    /// keeps a runaway script or habit from burying the pickers and filters.
    /// </summary>
    public const int MaxPerBoard = 100;

    public Guid Id { get; set; }
    public Guid BoardId { get; set; }
    public string Name { get; set; } = "";
    /// <summary>The name upper-cased (invariant): the unique index that makes "Video" and "video" the same label.</summary>
    public string NormalizedName { get; set; } = "";
    public LabelColor Color { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? DeletedAt { get; set; }

    public Board Board { get; set; } = null!;

    public static string Normalize(string name) => name.ToUpperInvariant();
}

/// <summary>A label on a ticket. Removed with either of them.</summary>
public class TicketLabel
{
    public Guid TicketId { get; set; }
    public Guid LabelId { get; set; }

    public Ticket Ticket { get; set; } = null!;
    public Label Label { get; set; } = null!;
}
