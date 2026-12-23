namespace MarketingKanban.Domain.Entities;

/// <summary>
/// The properties in the ticket panel that a board can put in its own order and hide (#196). The title, status and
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

    /// <summary>
    /// The <paramref name="known"/> fields as the board arranged them. One the board has no place for (added in a later
    /// version of the app) comes last and shows; a stored one that no longer exists is left out.
    /// </summary>
    public static IReadOnlyList<(string Key, bool IsHidden)> Arrange(
        IReadOnlyCollection<string> order, IReadOnlyCollection<string> hidden, IReadOnlyCollection<string> known) =>
        order.Where(known.Contains).Concat(known.Except(order)).Select(key => (key, hidden.Contains(key))).ToList();
}
