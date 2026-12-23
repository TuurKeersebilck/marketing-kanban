using MarketingKanban.Application.Abstractions;
using MarketingKanban.Domain.Entities;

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
}
