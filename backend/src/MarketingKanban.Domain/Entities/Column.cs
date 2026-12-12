namespace MarketingKanban.Domain.Entities;

/// <summary>
/// What a column means. Logic checks the category, never the column's name: "done" is
/// <see cref="Done"/>, wherever it sits and whatever it is called.
/// </summary>
public enum ColumnCategory
{
    /// <summary>Exactly one per board. Never shown on the board view: its tickets are the Backlog tab.</summary>
    Backlog,
    Unstarted,
    Started,
    /// <summary>Entering it sets CompletedAt; done tickets get no reminders and are never overdue.</summary>
    Done,
}

public class Column
{
    public const int MaxNameLength = 50;

    public Guid Id { get; set; }
    public Guid BoardId { get; set; }
    public string Name { get; set; } = "";
    public ColumnCategory Category { get; set; }

    /// <summary>Fractional index: ordered by plain byte comparison (the database column uses collation "C").</summary>
    public string Position { get; set; } = "";

    public Board Board { get; set; } = null!;

    /// <summary>
    /// The columns every new board starts with (business-rules#Columns), in order, with positions
    /// that sort correctly as strings.
    /// </summary>
    public static IReadOnlyList<(string Name, ColumnCategory Category, string Position)> Defaults { get; } =
    [
        ("Backlog", ColumnCategory.Backlog, "a0"),
        ("To Do", ColumnCategory.Unstarted, "a1"),
        ("In Progress", ColumnCategory.Started, "a2"),
        ("Review", ColumnCategory.Started, "a3"),
        ("Done", ColumnCategory.Done, "a4"),
    ];
}
