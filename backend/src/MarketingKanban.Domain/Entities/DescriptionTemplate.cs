namespace MarketingKanban.Domain.Entities;

/// <summary>
/// A text to start a ticket's description from (business-rules#Description templates, #192). Copied into the ticket, so
/// changing or deleting it never changes one. Names are unique on the board, case-insensitive. Removed with its board.
/// </summary>
public class DescriptionTemplate : IDeletable
{
    public const int MaxNameLength = 50;
    /// <summary>An empty description shows a button for each.</summary>
    public const int MaxPerBoard = 20;

    public Guid Id { get; set; }
    public Guid BoardId { get; set; }
    public string Name { get; set; } = "";
    public string NormalizedName { get; set; } = "";
    /// <summary>Sanitized like a description, without images: those are attachments of one ticket.</summary>
    public string Body { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? DeletedAt { get; set; }

    public Board Board { get; set; } = null!;

    public static string Normalize(string name) => name.ToUpperInvariant();
}
