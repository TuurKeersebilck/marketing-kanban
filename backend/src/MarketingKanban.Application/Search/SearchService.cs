using System.Text.RegularExpressions;
using MarketingKanban.Application.Abstractions;
using MarketingKanban.Application.Authorization;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;

namespace MarketingKanban.Application.Search;

/// <param name="Snippet">Text around the match when only the description or a comment matched; else null.</param>
/// <param name="InComment">The match, and so the snippet, is from a comment (#259).</param>
public sealed record SearchResultDto(
    Guid Id, Guid BoardId, string BoardName, string BoardPrefix, string Key, string Title, string ColumnName,
    bool IsArchived, string? Snippet, bool InComment);

/// <summary>
/// Ticket search (business-rules#Search, #33): by key (<c>MKT-12</c>, <c>mkt12</c>, <c>12</c>), title, description
/// and comment text (#259), case-insensitive, only on boards the caller can see.
/// </summary>
public sealed partial class SearchService(IAppDbContext db, IAccessService access, ITicketSearch search)
{
    public const int MaxQueryLength = 100;
    public const int QuickJumpLimit = 20;
    public const int BoardLimit = 1000;
    private const int SnippetRadius = 60;

    /// <summary>The quick jump: best matches across every board the caller can see, archived tickets after active ones.</summary>
    public async Task<IReadOnlyList<SearchResultDto>> SearchAsync(string? q, CancellationToken ct)
    {
        var query = Parse(q);
        if (query is null)
            return [];
        var boards = await access.VisibleBoardsAsync(ct);
        var rows = await search.SearchAsync(db.Tickets.Where(t => boards.Any(b => b.Id == t.BoardId)), query, QuickJumpLimit, ct);
        return rows.Select(r => new SearchResultDto(r.Id, r.BoardId, r.BoardName, r.Prefix, Ticket.FormatKey(r.Prefix, r.Number),
            r.Title, r.ColumnName, r.IsArchived, r.Rank >= 3 ? Snippet(r.Text, q!.Trim()) : null, r.Rank == 4)).ToList();
    }

    /// <summary>The board's search box: ids of the active tickets on this board that match.</summary>
    public async Task<IReadOnlyList<Guid>> BoardTicketIdsAsync(Guid boardId, string? q, CancellationToken ct)
    {
        await access.RequireAsync(Permission.BoardView, boardId, ct);
        var query = Parse(q);
        if (query is null)
            return [];
        return await search.IdsAsync(db.Tickets.Where(t => t.BoardId == boardId && !t.IsArchived), query, BoardLimit, ct);
    }

    /// <summary>Null when there is nothing to search for: under 2 characters (a bare number still counts) or too long.</summary>
    internal static TicketSearchQuery? Parse(string? q)
    {
        q = q?.Trim();
        if (string.IsNullOrEmpty(q) || q.Length > MaxQueryLength)
            return null;
        var key = KeyPattern().Match(q);
        string? prefix = null;
        int? number = null;
        if (key.Success && int.TryParse(key.Groups["number"].Value, out var n))
        {
            number = n;
            prefix = key.Groups["prefix"].Success ? key.Groups["prefix"].Value.ToUpperInvariant() : null;
        }
        if (q.Length < 2 && number is null)
            return null;
        var text = Escape(q);
        return new TicketSearchQuery("%" + text + "%", text + "%", prefix, number);
    }

    /// <summary>LIKE's wildcards and the escape character itself, taken literally.</summary>
    private static string Escape(string s) => s.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");

    internal static string? Snippet(string? text, string q)
    {
        if (string.IsNullOrEmpty(text))
            return null;
        var at = text.IndexOf(q, StringComparison.OrdinalIgnoreCase);
        if (at < 0)
            return text.Length <= SnippetRadius * 2 ? text : text[..(SnippetRadius * 2)] + "…";
        var start = Math.Max(0, at - SnippetRadius);
        var end = Math.Min(text.Length, at + q.Length + SnippetRadius);
        // Not in the middle of a surrogate pair.
        if (start > 0 && char.IsLowSurrogate(text[start])) start--;
        if (end < text.Length && char.IsLowSurrogate(text[end])) end++;
        return (start > 0 ? "…" : "") + text[start..end].Trim() + (end < text.Length ? "…" : "");
    }

    [GeneratedRegex(@"^(?:(?<prefix>[A-Za-z]{2,6})-?)?(?<number>\d{1,9})$")]
    private static partial Regex KeyPattern();
}
