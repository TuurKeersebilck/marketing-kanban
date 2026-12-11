using MarketingKanban.Application.Abstractions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace MarketingKanban.Application.Attachments;

public sealed record SweepResult(int UnusedInlineImages, int OrphanFiles);

/// <summary>
/// The daily cleanup (business-rules#Attachments):
/// <list type="number">
/// <item>Inline images older than <see cref="InlineGrace"/> that no description on their board links any
/// more: removed from the description, never inserted (upload then cancelled), or pasted and then undone.
/// Waiting a day keeps undo working and never races an autosave that hasn't sent the image yet. Any
/// description of the board counts, because an image copied into another ticket links the same file.</item>
/// <item>Files with no row, older than <see cref="OrphanGrace"/>: a delete whose file removal failed, a
/// ticket deleted while an upload ran, an upload that crashed before its row.</item>
/// </list>
/// </summary>
public sealed class AttachmentSweeper(IAppDbContext db, IAttachmentStorage storage, TimeProvider time, ILogger<AttachmentSweeper> logger)
{
    public static readonly TimeSpan InlineGrace = TimeSpan.FromHours(24);
    public static readonly TimeSpan OrphanGrace = TimeSpan.FromHours(1);

    public async Task<SweepResult> SweepAsync(CancellationToken ct)
    {
        var now = time.GetUtcNow();

        var inlineCutoff = now - InlineGrace;
        var candidates = await db.Attachments.AsNoTracking().Where(a => a.IsInline && a.CreatedAt < inlineCutoff)
            .Select(a => new { a.Id, a.BoardId }).ToListAsync(ct);
        var unused = new List<Guid>();
        foreach (var a in candidates)
        {
            var url = $"/attachments/{a.Id}";
            // Recurring templates copy descriptions (and their images) into new tickets: their links count too.
            if (!await db.Tickets.AnyAsync(t => t.BoardId == a.BoardId && t.Description != null && t.Description.Contains(url), ct)
                && !await db.RecurringTasks.AnyAsync(r => r.BoardId == a.BoardId && r.Description != null && r.Description.Contains(url), ct))
                unused.Add(a.Id);
        }
        if (unused.Count > 0)
            await db.Attachments.Where(a => unused.Contains(a.Id)).ExecuteDeleteAsync(ct);
        foreach (var id in unused)
            storage.Delete(id); // never throws: one stuck file doesn't stop the rest

        var orphanCutoff = now - OrphanGrace;
        var old = storage.List().Where(f => f.WrittenAt < orphanCutoff).Select(f => f.Id).Distinct().ToList();
        var orphans = new List<Guid>();
        foreach (var batch in old.Chunk(500))
        {
            var known = await db.Attachments.Where(a => batch.Contains(a.Id)).Select(a => a.Id).ToListAsync(ct);
            orphans.AddRange(batch.Except(known));
        }
        orphans = orphans.Where(storage.Delete).ToList();

        if (unused.Count + orphans.Count > 0)
            logger.LogInformation("Attachment sweep removed {Inline} unused inline images and {Orphans} orphan files", unused.Count, orphans.Count);
        return new SweepResult(unused.Count, orphans.Count);
    }
}
