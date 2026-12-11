using MarketingKanban.Application.Abstractions;
using MarketingKanban.Domain.Entities;
using MarketingKanban.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace MarketingKanban.Infrastructure.Text;

/// <summary>ILIKE on title and description text (trigram indexes, TicketConfiguration) and an exact key.</summary>
public sealed class TicketSearch(AppDbContext db) : ITicketSearch
{
    public async Task<IReadOnlyList<TicketSearchRow>> SearchAsync(IQueryable<Ticket> tickets, TicketSearchQuery q, int limit, CancellationToken ct)
    {
        var rows = await Matching(tickets, q)
            .Select(t => new
            {
                t.Id, t.BoardId, BoardName = t.Board.Name, t.Board.Prefix, t.Number, t.Title, ColumnName = t.Column.Name, t.IsArchived,
                Rank = (q.Number != null && t.Number == q.Number && (q.Prefix == null || t.Board.Prefix == q.Prefix)) ? 0
                    : EF.Functions.ILike(t.Title, q.StartsWith, "\\") ? 1
                    : EF.Functions.ILike(t.Title, q.Contains, "\\") ? 2 : 3,
                t.UpdatedAt,
            })
            .OrderBy(t => t.Rank).ThenBy(t => t.IsArchived).ThenByDescending(t => t.UpdatedAt).ThenBy(t => t.Id)
            .Take(limit)
            .ToListAsync(ct);

        // Only for rows found by their description, fetched after: the ranking query stays small.
        var textIds = rows.Where(r => r.Rank == 3).Select(r => r.Id).ToList();
        var texts = textIds.Count == 0
            ? new Dictionary<Guid, string?>()
            : await db.Tickets.Where(t => textIds.Contains(t.Id)).ToDictionaryAsync(t => t.Id, t => t.DescriptionText, ct);
        return rows.Select(r => new TicketSearchRow(r.Id, r.BoardId, r.BoardName, r.Prefix, r.Number, r.Title, r.ColumnName,
            r.IsArchived, r.Rank, texts.GetValueOrDefault(r.Id))).ToList();
    }

    public async Task<IReadOnlyList<Guid>> IdsAsync(IQueryable<Ticket> tickets, TicketSearchQuery q, int limit, CancellationToken ct) =>
        await Matching(tickets, q).OrderBy(t => t.Id).Select(t => t.Id).Take(limit).ToListAsync(ct);

    private static IQueryable<Ticket> Matching(IQueryable<Ticket> tickets, TicketSearchQuery q) =>
        tickets.Where(t =>
            (q.Number != null && t.Number == q.Number && (q.Prefix == null || t.Board.Prefix == q.Prefix))
            || EF.Functions.ILike(t.Title, q.Contains, "\\")
            || (t.DescriptionText != null && EF.Functions.ILike(t.DescriptionText, q.Contains, "\\")));
}
