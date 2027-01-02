namespace MarketingKanban.Domain.Entities;

/// <summary>
/// Filters of a board's filter bar under a name (business-rules#Saved filters, #261). Of one person on one board: nobody else
/// sees them, an admin neither. Names are unique for that person and board, case-insensitive.
/// </summary>
public class SavedFilter
{
    public const int MaxNameLength = 50;
    /// <summary>They are all in one menu.</summary>
    public const int MaxPerBoard = 20;
    /// <summary>Room for about two hundred chosen labels and people.</summary>
    public const int MaxQueryLength = 8_000;

    /// <summary>What the filter bar sets.</summary>
    private static readonly HashSet<string> Keys = ["assignee", "label", "priority", "due", "q"];

    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public Guid BoardId { get; set; }
    public string Name { get; set; } = "";
    public string NormalizedName { get; set; } = "";
    /// <summary>As in the address of the filtered board, "assignee=me&amp;due=week". Filtering is the browser's work, so it knows what it means.</summary>
    public string Query { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }

    public User User { get; set; } = null!;
    public Board Board { get; set; } = null!;

    public static string Normalize(string name) => name.ToUpperInvariant();

    /// <summary>Only filters, each once and with a value. Which label or person it is doesn't matter here: those can go later too.</summary>
    public static bool IsQuery(string query) =>
        query.Length is > 0 and <= MaxQueryLength && query.All(c => c is > ' ' and <= '~')
        && query.Split('&').Select(part => part.Split('=')).ToList() is var parts
        && parts.All(p => p.Length == 2 && p[1].Length > 0 && Keys.Contains(p[0])) && parts.DistinctBy(p => p[0]).Count() == parts.Count;
}
