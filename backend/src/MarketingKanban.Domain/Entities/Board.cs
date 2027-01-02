using System.Text.RegularExpressions;

namespace MarketingKanban.Domain.Entities;

/// <summary>A kanban board with its own ticket prefix, members and columns.</summary>
public partial class Board
{
    public const int MaxNameLength = 100;

    /// <summary>Room for a few words and a long address of a shared document.</summary>
    public const int MaxSubtitleLength = 500;

    public Guid Id { get; set; }
    public string Name { get; set; } = "";

    /// <summary>One line under the name (#291), plain text: the app makes links of the addresses in it. Null: none.</summary>
    public string? Subtitle { get; set; }

    /// <summary>Ticket key prefix, e.g. MKT: 2 to 6 uppercase letters, unique. Locked once the board had a ticket.</summary>
    public string Prefix { get; set; } = "";

    /// <summary>Archived boards are read-only: see RolePermissions.Grants.</summary>
    public bool IsArchived { get; set; }

    /// <summary>
    /// The last ticket number handed out. Only goes up, in one atomic UPDATE ... RETURNING (#15), so
    /// numbers are never reused, not even after a delete. Above 0 means ticket keys with this prefix exist.
    /// </summary>
    public int TicketCounter { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public const int MaxAutoArchiveDays = 365;

    /// <summary>
    /// Archive tickets in a Done column this many days after they were completed (#68); null: off.
    /// </summary>
    public int? AutoArchiveDays { get; set; }

    /// <summary>
    /// The ticket panel's properties in this board's order (#196, keys of <see cref="TicketFields"/>). Empty: the default order.
    /// </summary>
    public string[] FieldOrder { get; set; } = [];

    /// <summary>The ones the panel leaves out. Display only: their values stay.</summary>
    public string[] HiddenFields { get; set; } = [];

    public ICollection<BoardMember> Members { get; } = new List<BoardMember>();
    public ICollection<Column> Columns { get; } = new List<Column>();

    public bool PrefixLocked => TicketCounter > 0;

    public static bool IsValidPrefix(string prefix) => PrefixPattern().IsMatch(prefix);

    [GeneratedRegex("^[A-Z]{2,6}$")]
    private static partial Regex PrefixPattern();
}
