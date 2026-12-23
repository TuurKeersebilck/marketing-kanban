namespace MarketingKanban.Domain.Entities;

/// <summary>
/// The properties in the ticket panel that a board can put in its own order and hide (#196),
/// together with its custom fields (<see cref="CustomField"/>). The title, status and
/// description aren't among them: those always show.
/// </summary>
public static class TicketFields
{
    public const string Assignees = "assignees";
    public const string Reporter = "reporter";
    public const string Labels = "labels";
    public const string DueDate = "dueDate";
    public const string Priority = "priority";

    /// <summary>In the default order.</summary>
    public static readonly IReadOnlyList<string> BuiltIn = [Assignees, Reporter, Labels, DueDate, Priority];

    /// <summary>Names a custom field can't have: the ticket already shows a field called that.</summary>
    public static readonly IReadOnlyList<string> ReservedNames =
        ["Title", "Status", "Description", "Assignees", "Assignee", "Reporter", "Labels", "Due date", "Priority", "Watchers"];

    /// <summary>What the ticket calls a built-in field.</summary>
    public static string NameOf(string key) => key switch
    {
        Assignees => "Assignees",
        Reporter => "Reporter",
        Labels => "Labels",
        DueDate => "Due date",
        Priority => "Priority",
        _ => throw new ArgumentOutOfRangeException(nameof(key), key, null),
    };

    /// <summary>
    /// The <paramref name="known"/> fields as the board arranged them. One the board has no place for (added in a later
    /// version of the app) comes last and shows; a stored one that no longer exists is left out.
    /// </summary>
    public static IReadOnlyList<(string Key, bool IsHidden)> Arrange(
        IReadOnlyCollection<string> order, IReadOnlyCollection<string> hidden, IReadOnlyCollection<string> known) =>
        order.Where(known.Contains).Concat(known.Except(order)).Select(key => (key, hidden.Contains(key))).ToList();
}
