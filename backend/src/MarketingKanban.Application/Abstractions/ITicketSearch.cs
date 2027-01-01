using MarketingKanban.Domain.Entities;

namespace MarketingKanban.Application.Abstractions;

/// <summary>What to look for: a LIKE pattern (wildcards in the text already escaped with a backslash) and, for a key, its parts.</summary>
public sealed record TicketSearchQuery(string Contains, string StartsWith, string? Prefix, int? Number);

/// <param name="Rank">0 key, 1 title starts with it, 2 title contains it, 3 the description, 4 only a comment.</param>
/// <param name="Text">Where it was found, for rank 3 and 4: the description's words, or those of the newest comment that has it.</param>
public sealed record TicketSearchRow(
    Guid Id, Guid BoardId, string BoardName, string Prefix, int Number, string Title, string ColumnName, bool IsArchived,
    int Rank, string? Text);

/// <summary>The search queries (#33): case-insensitive matching is the database's, so they live in Infrastructure.</summary>
public interface ITicketSearch
{
    /// <summary>Best first: rank, active before archived, recently changed first. A ticket once, however many comments match.</summary>
    Task<IReadOnlyList<TicketSearchRow>> SearchAsync(IQueryable<Ticket> tickets, TicketSearchQuery query, int limit, CancellationToken ct);

    Task<IReadOnlyList<Guid>> IdsAsync(IQueryable<Ticket> tickets, TicketSearchQuery query, int limit, CancellationToken ct);
}
