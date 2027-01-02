using MarketingKanban.Application.Abstractions;
using MarketingKanban.Domain.Entities;
using MarketingKanban.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace MarketingKanban.Infrastructure.Text;

/// <summary>ILIKE on the text of titles, descriptions and comments (trigram indexes, TicketConfiguration) and an exact key.</summary>
public sealed class TicketSearch(AppDbContext db) : ITicketSearch
{
    public async Task<IReadOnlyList<TicketSearchRow>> SearchAsync(IQueryable<Ticket> tickets, TicketSearchQuery q, int limit, CancellationToken ct)
    {
        var matching = Matching(tickets, q);
        var rows = await tickets.Where(t => matching.Contains(t.Id))
            .Select(t => new
            {
                t.Id, t.BoardId, BoardName = t.Board.Name, t.Board.Prefix, t.Number, t.Title, ColumnName = t.Column.Name, t.IsArchived,
                Rank = (q.Number != null && t.Number == q.Number && (q.Prefix == null || t.Board.Prefix == q.Prefix)) ? 0
                    : EF.Functions.ILike(t.Title, q.StartsWith, "\\") ? 1
                    : EF.Functions.ILike(t.Title, q.Contains, "\\") ? 2
                    : t.DescriptionText != null && EF.Functions.ILike(t.DescriptionText, q.Contains, "\\") ? 3 : 4,
                t.UpdatedAt,
            })
            .OrderBy(t => t.Rank).ThenBy(t => t.IsArchived).ThenByDescending(t => t.UpdatedAt).ThenBy(t => t.Id)
            .Take(limit)
            .ToListAsync(ct);

        // Only for rows found by their description or a comment, fetched after: the ranking query stays small.
        var byDescription = rows.Where(r => r.Rank == 3).Select(r => r.Id).ToList();
        var byComment = rows.Where(r => r.Rank == 4).Select(r => r.Id).ToList();
        var texts = new Dictionary<Guid, string?>();
        if (byDescription.Count > 0)
            texts = await db.Tickets.Where(t => byDescription.Contains(t.Id)).ToDictionaryAsync(t => t.Id, t => t.DescriptionText, ct);
        if (byComment.Count > 0)
            foreach (var comment in await db.Comments
                         .Where(c => byComment.Contains(c.TicketId) && EF.Functions.ILike(c.BodyText!, q.Contains, "\\"))
                         .GroupBy(c => c.TicketId)
                         .Select(g => g.OrderByDescending(c => c.CreatedAt).ThenByDescending(c => c.Id).Select(c => new { c.TicketId, c.BodyText }).First())
                         .ToListAsync(ct))
                texts[comment.TicketId] = comment.BodyText;
        return rows.Select(r => new TicketSearchRow(r.Id, r.BoardId, r.BoardName, r.Prefix, r.Number, r.Title, r.ColumnName,
            r.IsArchived, r.Rank, texts.GetValueOrDefault(r.Id))).ToList();
    }

    public async Task<IReadOnlyList<Guid>> IdsAsync(IQueryable<Ticket> tickets, TicketSearchQuery q, int limit, CancellationToken ct) =>
        await Matching(tickets, q).OrderBy(id => id).Take(limit).ToListAsync(ct);

    /// <summary>
    /// The ids of what matches, each once. A union and not one condition with "or" (#259): with that over two tables Postgres reads
    /// every ticket instead of using the indexes (100,000 comments on a Raspberry Pi 5: 90 ms, this 2).
    /// </summary>
    private static IQueryable<Guid> Matching(IQueryable<Ticket> tickets, TicketSearchQuery q)
    {
        var ids = tickets
            .Where(t => EF.Functions.ILike(t.Title, q.Contains, "\\") || (t.DescriptionText != null && EF.Functions.ILike(t.DescriptionText, q.Contains, "\\")))
            .Select(t => t.Id)
            .Union(tickets.SelectMany(t => t.Comments).Where(c => EF.Functions.ILike(c.BodyText!, q.Contains, "\\")).Select(c => c.TicketId));
        return q.Number is null ? ids
            : ids.Union(tickets.Where(t => t.Number == q.Number && (q.Prefix == null || t.Board.Prefix == q.Prefix)).Select(t => t.Id));
    }
}
