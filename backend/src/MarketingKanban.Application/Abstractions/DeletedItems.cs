using MarketingKanban.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace MarketingKanban.Application.Abstractions;

/// <summary>Deleted things (#231) are left out of every query by a query filter with this name.</summary>
public static class DeletedItems
{
    public const string Filter = "Deleted";

    /// <summary>
    /// Deleted ones too. For the whole query: also what it joins or looks up in another table. Only for restoring, deleting
    /// for good, and what must keep up with deleted things (files, someone leaving a board, a column that goes).
    /// </summary>
    public static IQueryable<T> WithDeleted<T>(this IQueryable<T> query) where T : class => query.IgnoreQueryFilters([Filter]);

    /// <summary>Only the deleted ones.</summary>
    public static IQueryable<T> OnlyDeleted<T>(this IQueryable<T> query) where T : class, IDeletable =>
        query.WithDeleted().Where(x => x.DeletedAt != null);

    /// <summary>
    /// Marks these as deleted and gives the number of rows: 0 when someone else just did. In the caller's transaction,
    /// together with <see cref="Record"/>.
    /// </summary>
    public static Task<int> MarkDeletedAsync<T>(this IQueryable<T> query, DateTimeOffset now, CancellationToken ct) where T : class, IDeletable =>
        query.ExecuteUpdateAsync(s => s.SetProperty(x => x.DeletedAt, now), ct);

    /// <summary>
    /// Makes it restorable from the board's Activity page, saved with the caller's changes. <paramref name="activityId"/>: the
    /// line on that page that says it was deleted.
    /// </summary>
    public static void Record(this DbSet<Deletion> deletions, DeletedKind kind, Guid boardId, Guid itemId, string name, Guid deletedById,
        DateTimeOffset now, Guid activityId, Guid? ticketId = null, Guid? authorId = null) =>
        deletions.Add(new Deletion
        {
            Id = Guid.NewGuid(), BoardId = boardId, Kind = kind, ItemId = itemId, TicketId = ticketId, Name = name,
            AuthorId = authorId, DeletedById = deletedById, DeletedAt = now, ActivityId = activityId,
        });
}
