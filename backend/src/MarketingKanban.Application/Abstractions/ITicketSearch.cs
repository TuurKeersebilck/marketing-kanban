using MarketingKanban.Domain.Entities;

namespace MarketingKanban.Application.Abstractions;

/// <summary>What to look for: a LIKE pattern (wildcards in the text already escaped with a backslash) and, for a key, its parts.</summary>
public sealed record TicketSearchQuery(string Contains, string StartsWith, string? Prefix, int? Number);

/// <param name="Rank">0 key, 1 title starts with it, 2 title contains it, 3 only the description.</param>
public sealed record TicketSearchRow(
    Guid Id, Guid BoardId, string BoardName, string Prefix, int Number, string Title, string ColumnName, bool IsArchived,
    int Rank, string? DescriptionText);

/// <summary>The search queries (#33): case-insensitive matching is the database's, so they live in Infrastructure.</summary>
public interface ITicketSearch
{
    /// <summary>Best first: rank, active before archived, recently changed first. Description text only for rank 3.</summary>
    Task<IReadOnlyList<TicketSearchRow>> SearchAsync(IQueryable<Ticket> tickets, TicketSearchQuery query, int limit, CancellationToken ct);

    Task<IReadOnlyList<Guid>> IdsAsync(IQueryable<Ticket> tickets, TicketSearchQuery query, int limit, CancellationToken ct);
}
