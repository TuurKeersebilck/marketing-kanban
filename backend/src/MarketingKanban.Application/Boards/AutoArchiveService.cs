using MarketingKanban.Application.Abstractions;
using MarketingKanban.Application.Authorization;
using MarketingKanban.Application.Workspaces;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;
using MarketingKanban.Domain.Exceptions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace MarketingKanban.Application.Boards;

/// <param name="Days">Null: off.</param>
/// <param name="WouldArchive">How many tickets a run now would archive with <paramref name="Days"/> (or the asked preview).</param>
public sealed record AutoArchiveDto(int? Days, int WouldArchive);

/// <summary>
/// Archiving Done tickets automatically N days after they were completed (business-rules#Tickets, #68). The
/// same archive as a manual one, logged as an Archived row by Automation (no actor). A fixed board setting,
/// not a rule builder.
/// </summary>
public sealed class AutoArchiveService(IAppDbContext db, IAccessService access, WorkspaceClock clock, TimeProvider time,
    Activity.BoardLog log, Realtime.IBoardEvents events, ILogger<AutoArchiveService> logger)
{
    /// <param name="previewDays">Count for this many days instead of the saved setting (the form, before saving).</param>
    public async Task<AutoArchiveDto> GetAsync(Guid boardId, int? previewDays, CancellationToken ct)
    {
        await access.RequireAsync(Permission.BoardManage, boardId, ct);
        var days = await db.Boards.Where(b => b.Id == boardId).Select(b => b.AutoArchiveDays).SingleAsync(ct);
        if (previewDays is { } preview)
            days = Valid(preview);
        return new AutoArchiveDto(days, days is { } n ? await Due(boardId, await CutoffAsync(n, ct)).CountAsync(ct) : 0);
    }

    public async Task<AutoArchiveDto> SetAsync(Guid boardId, int? days, CancellationToken ct)
    {
        await access.RequireAsync(Permission.BoardManage, boardId, ct);
        if (days is { } n)
            Valid(n);
        await using (var tx = await db.Database.BeginTransactionAsync(ct))
        {
            await db.LockBoardAsync(boardId, ct);
            var board = await db.Boards.SingleAsync(b => b.Id == boardId, ct);
            log.Changed(boardId, BoardSubject.Board, board.Name, BoardDetail.AutoArchive, board.AutoArchiveDays?.ToString(), days?.ToString());
            board.AutoArchiveDays = days;
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        await events.BoardChangedAsync(boardId, CancellationToken.None); // an admin with the Activity page open
        return new AutoArchiveDto(days, days is { } d ? await Due(boardId, await CutoffAsync(d, ct)).CountAsync(ct) : 0);
    }

    /// <summary>The worker's pass over every board that has it on (not archived boards). Returns how many it archived.</summary>
    public async Task<int> RunAsync(CancellationToken ct)
    {
        var boards = await db.Boards.AsNoTracking().Where(b => b.AutoArchiveDays != null && !b.IsArchived)
            .Select(b => new { b.Id, Days = b.AutoArchiveDays!.Value }).ToListAsync(ct);
        var archived = 0;
        foreach (var board in boards)
        {
            var cutoff = await CutoffAsync(board.Days, ct);
            var ids = await Due(board.Id, cutoff).Select(t => t.Id).ToListAsync(ct);
            var before = archived;
            foreach (var id in ids)
            {
                try
                {
                    archived += await ArchiveAsync(board.Id, id, cutoff, ct) ? 1 : 0;
                }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    logger.LogError(ex, "Auto-archive of ticket {TicketId} failed; trying again on the next pass", id);
                }
                finally
                {
                    db.ChangeTracker.Clear();
                }
            }
            if (archived > before)
                await events.BoardChangedAsync(board.Id, ct); // live boards drop the archived cards
        }
        return archived;
    }

    /// <summary>One ticket, if it still qualifies (checked in the UPDATE itself): two runs at once archive it once.</summary>
    private async Task<bool> ArchiveAsync(Guid boardId, Guid ticketId, DateTimeOffset cutoff, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var changed = await Due(boardId, cutoff).Where(t => t.Id == ticketId)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.IsArchived, true).SetProperty(t => t.ArchivedAt, now).SetProperty(t => t.UpdatedAt, now), ct);
        if (changed == 0)
            return false;
        db.TicketActivity.Add(new TicketActivity { Id = Guid.NewGuid(), TicketId = ticketId, BoardId = boardId, ActorId = null, Type = TicketActivityType.Archived, CreatedAt = now });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return true;
    }

    /// <summary>Active tickets in a Done column completed, and not restored since, before <paramref name="cutoff"/>.</summary>
    private IQueryable<Ticket> Due(Guid boardId, DateTimeOffset cutoff) =>
        db.Tickets.Where(t => t.BoardId == boardId && !t.IsArchived && t.Column.Category == ColumnCategory.Done
                              && t.CompletedAt != null && t.CompletedAt < cutoff && (t.RestoredAt == null || t.RestoredAt < cutoff));

    /// <summary>
    /// Completed on a day at least <paramref name="days"/> days before today (workspace timezone): before the
    /// start of the day <c>today - days + 1</c>, as a UTC moment.
    /// </summary>
    private async Task<DateTimeOffset> CutoffAsync(int days, CancellationToken ct)
    {
        var zone = await clock.ZoneAsync(ct);
        var day = (await clock.TodayAsync(ct)).AddDays(-days + 1).ToDateTime(TimeOnly.MinValue);
        return new DateTimeOffset(day, zone.GetUtcOffset(day)).ToUniversalTime();
    }

    private static int Valid(int days) =>
        days is >= 1 and <= Board.MaxAutoArchiveDays
            ? days
            : throw new ValidationException("VALIDATION_FAILED", "Some fields are invalid.",
                new Dictionary<string, string[]> { ["days"] = [$"Choose 1 to {Board.MaxAutoArchiveDays} days."] });
}
