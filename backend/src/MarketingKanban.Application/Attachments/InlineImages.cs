using MarketingKanban.Application.Abstractions;
using MarketingKanban.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace MarketingKanban.Application.Attachments;

/// <summary>
/// Which images in descriptions are still needed. Copying a description to another ticket, or to a recurring ticket,
/// links the same file, so any description of the board counts, not only that of the ticket it was uploaded to. Those of
/// deleted tickets and recurring tickets count too: they can be put back (#231).
/// </summary>
internal static class InlineImages
{
    /// <param name="besides">A ticket that doesn't count, because it is about to be deleted.</param>
    public static IQueryable<Attachment> Shown(IAppDbContext db, Guid? besides = null) =>
        db.Attachments.WithDeleted().Where(a => a.IsInline
            && (db.Tickets.Any(t => t.BoardId == a.BoardId && t.Id != besides && t.Description != null && t.Description.Contains("/attachments/" + a.Id.ToString()))
                || db.RecurringTasks.Any(r => r.BoardId == a.BoardId && r.Description != null && r.Description.Contains("/attachments/" + a.Id.ToString()))));

    /// <summary>
    /// Whether an image without a ticket of its own (#217) is only left in descriptions that are deleted: it is closed like
    /// them, until one is put back. An image in no description at all isn't: it can still be in a text nobody saved yet.
    /// Deleted ones first: there are few, and mostly that settles it.
    /// </summary>
    public static async Task<bool> OnlyInDeletedAsync(IAppDbContext db, Guid boardId, Guid imageId, CancellationToken ct)
    {
        var link = "/attachments/" + imageId;
        return (await In(db.Tickets.OnlyDeleted(), db.RecurringTasks.OnlyDeleted())) && !await In(db.Tickets, db.RecurringTasks);

        async Task<bool> In(IQueryable<Ticket> tickets, IQueryable<RecurringTask> recurring) =>
            await tickets.AnyAsync(t => t.BoardId == boardId && t.Description != null && t.Description.Contains(link), ct)
            || await recurring.AnyAsync(r => r.BoardId == boardId && r.Description != null && r.Description.Contains(link), ct);
    }
}
