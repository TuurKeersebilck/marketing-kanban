using MarketingKanban.Application.Abstractions;
using MarketingKanban.Application.Authorization;
using MarketingKanban.Application.Tickets;
using MarketingKanban.Application.Workspaces;
using MarketingKanban.Domain;
using MarketingKanban.Domain.Entities;
using MarketingKanban.Domain.Ordering;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace MarketingKanban.Application.Recurring;

/// <summary>
/// Creates the tickets of recurring templates (business-rules#Recurring tickets): each occurrence at 06:00
/// workspace time, due on its date, at the bottom of the template's column, with its assignees (those still
/// assignable) and labels. Missed occurrences (server down) are caught up. A date is never created twice:
/// <see cref="RecurringOccurrence"/>'s key is (template, date), so a second run or a parallel instance gets
/// a unique violation and moves on.
/// </summary>
public sealed class RecurringTicketGenerator(IAppDbContext db, WorkspaceClock clock, TimeProvider time,
    IDescriptionSanitizer sanitizer, Realtime.IBoardEvents events, ILogger<RecurringTicketGenerator> logger)
{
    /// <summary>Per template and pass: a long outage catches up over a few passes, not in one huge one.</summary>
    public const int MaxPerTemplate = 31;

    private const int BatchSize = 100;

    /// <summary>How long a template that failed waits before the next try.</summary>
    public static readonly TimeSpan RetryAfter = TimeSpan.FromHours(1);

    /// <summary>Creates every due occurrence. Returns how many tickets it created.</summary>
    public async Task<int> ProcessDueAsync(CancellationToken ct)
    {
        var now = time.GetUtcNow();
        var zone = await clock.ZoneAsync(ct);
        var today = await clock.TodayAsync(ct);
        var retryBefore = now - RetryAfter;
        var due = await db.RecurringTasks.AsNoTracking()
            .Where(r => !r.IsPaused && r.NextRunDate != null && r.NextRunDate <= today && (r.LastFailedAt == null || r.LastFailedAt < retryBefore))
            // Ones that failed before go last: they can't crowd healthy ones out of a batch.
            .OrderBy(r => r.LastFailedAt != null).ThenBy(r => r.NextRunDate).ThenBy(r => r.Id).Take(BatchSize)
            .Select(r => r.Id).ToListAsync(ct);
        var created = 0;
        var changedBoards = new HashSet<Guid>();
        foreach (var id in due)
        {
            try
            {
                var (made, boardId) = await RunTemplateAsync(id, now, zone, ct);
                created += made;
                if (made > 0)
                    changedBoards.Add(boardId);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                // One broken template mustn't stop the others: it keeps its date and is tried again after RetryAfter.
                logger.LogError(ex, "Recurring template {TemplateId} failed; trying again in an hour", id);
                db.ChangeTracker.Clear();
                await db.RecurringTasks.Where(r => r.Id == id).ExecuteUpdateAsync(s => s.SetProperty(r => r.LastFailedAt, now), ct);
            }
            finally
            {
                db.ChangeTracker.Clear();
            }
        }
        foreach (var boardId in changedBoards) // live boards show the new tickets
            await events.BoardChangedAsync(boardId, ct);
        return created;
    }

    /// <summary>How many tickets this template created, and on which board.</summary>
    private async Task<(int Created, Guid BoardId)> RunTemplateAsync(Guid id, DateTimeOffset now, TimeZoneInfo zone, CancellationToken ct)
    {
        var created = 0;
        var boardId = Guid.Empty;
        for (var i = 0; i < MaxPerTemplate; i++)
        {
            var task = await db.RecurringTasks.AsNoTracking()
                .Where(r => r.Id == id).Select(r => new { Task = r, BoardArchived = r.Board.IsArchived }).SingleOrDefaultAsync(ct);
            // Deleted, paused or ended meanwhile, or the next date isn't due yet (06:00 hasn't come).
            if (task is null || task.Task.IsPaused || task.Task.NextRunDate is not { } date || Recurrence.RunAt(date, zone) > now)
                return (created, boardId);
            boardId = task.Task.BoardId;

            // An archived board is read-only: its dates pass without tickets (not caught up after a restore).
            if (!task.BoardArchived && await CreateAsync(id, boardId, date, now, ct))
                created++;
            db.ChangeTracker.Clear();
            // Only if nobody changed the template meanwhile (an edit sets its own next run). A success clears a past failure.
            await db.RecurringTasks.Where(r => r.Id == id && r.NextRunDate == date)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(r => r.NextRunDate, Recurrence.NextOccurrence(task.Task.Rule, date.AddDays(1)))
                    .SetProperty(r => r.LastFailedAt, (DateTimeOffset?)null), ct);
        }
        return (created, boardId);
    }

    /// <summary>
    /// One ticket for one date, in one transaction with its occurrence row. False: that date already had its ticket, or the
    /// template was deleted or got another date meanwhile.
    /// </summary>
    private async Task<bool> CreateAsync(Guid id, Guid boardId, DateOnly date, DateTimeOffset now, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.LockBoardAsync(boardId, ct); // a delete of the template or one of its labels, or a parallel run, waits until this is done
        var task = await db.RecurringTasks.AsNoTracking().Include(r => r.Assignees).Include(r => r.Labels).SingleOrDefaultAsync(r => r.Id == id, ct);
        if (task?.NextRunDate != date)
            return false;
        var occurrence = new RecurringOccurrence { RecurringTaskId = task.Id, OccurrenceDate = date, CreatedAt = now };
        db.RecurringOccurrences.Add(occurrence);
        try
        {
            // First, so of two runs the second fails here on the key, before taking a ticket number.
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (db.IsUniqueViolation(ex))
        {
            // That date is done (another run, or before a rule change). Anything else (deadlock, lost
            // connection) is rethrown: the date stays, to be tried again.
            await tx.RollbackAsync(ct);
            return false;
        }

        await db.Boards.Where(b => b.Id == task.BoardId)
            .ExecuteUpdateAsync(s => s.SetProperty(b => b.TicketCounter, b => b.TicketCounter + 1), ct);
        var number = await db.Boards.Where(b => b.Id == task.BoardId).Select(b => b.TicketCounter).SingleAsync(ct);
        var category = await db.Columns.Where(c => c.Id == task.ColumnId).Select(c => c.Category).SingleAsync(ct);
        var last = await db.Tickets.Where(t => t.ColumnId == task.ColumnId)
            .OrderByDescending(t => t.Position).Select(t => t.Position).FirstOrDefaultAsync(ct);

        var ticket = new Ticket
        {
            Id = Guid.NewGuid(), BoardId = task.BoardId, ColumnId = task.ColumnId, Number = number, Title = task.Title,
            DueDate = date, Priority = task.Priority, Position = FractionalIndex.Between(last, null),
            CompletedAt = category == ColumnCategory.Done ? now : null,
            CreatedById = task.CreatedById, ReporterId = task.CreatedById, CreatedAt = now, UpdatedAt = now,
        };
        ticket.SetDescription(task.Description, sanitizer);
        db.Tickets.Add(ticket);

        // People who can't see the board (left, disabled, demoted) are skipped, not assigned.
        var wanted = task.Assignees.Select(a => a.UserId).Append(task.CreatedById).Distinct().ToList();
        var assignable = await Assignees.Assignable(db, task.BoardId).Where(u => wanted.Contains(u.Id)).Select(u => u.Id).ToListAsync(ct);
        foreach (var userId in task.Assignees.Select(a => a.UserId).Where(assignable.Contains))
            db.TicketAssignees.Add(new TicketAssignee { TicketId = ticket.Id, UserId = userId, AssignedAt = now });
        // Watchers like a hand-made ticket: its assignees, and the template's creator in the place of the creator.
        foreach (var userId in assignable)
            db.TicketWatchers.Add(new TicketWatcher { TicketId = ticket.Id, UserId = userId, AddedAt = now });
        foreach (var label in task.Labels)
            db.TicketLabels.Add(new TicketLabel { TicketId = ticket.Id, LabelId = label.LabelId });
        db.TicketActivity.Add(new TicketActivity
        {
            Id = Guid.NewGuid(), TicketId = ticket.Id, BoardId = task.BoardId, ActorId = null, Type = TicketActivityType.CreatedByRecurrence,
            NewValue = task.Title, CreatedAt = now,
        });
        occurrence.TicketId = ticket.Id;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return true;
    }
}
