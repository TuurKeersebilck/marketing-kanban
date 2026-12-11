using MarketingKanban.Application.Abstractions;
using MarketingKanban.Application.Authorization;
using MarketingKanban.Application.Tickets;
using MarketingKanban.Application.Workspaces;
using MarketingKanban.Domain;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;
using MarketingKanban.Domain.Exceptions;
using Microsoft.EntityFrameworkCore;

namespace MarketingKanban.Application.Recurring;

/// <summary>What a template looks like to its form. Weekdays only for weekly rules, the month day only for monthly ones.</summary>
public sealed record RecurringTaskInput(
    string Title, string? Description, Guid ColumnId, TicketPriority? Priority,
    IReadOnlyList<Guid> AssigneeIds, IReadOnlyList<Guid> LabelIds,
    RecurrenceFrequency Frequency, int Interval, IReadOnlyList<DayOfWeek>? Weekdays, int? MonthDay,
    DateOnly StartDate, DateOnly? EndDate);

public sealed record RecurringTaskDto(
    Guid Id, string Title, string? Description, Guid ColumnId, TicketPriority? Priority,
    IReadOnlyList<UserRefDto> Assignees, IReadOnlyList<Guid> LabelIds,
    RecurrenceFrequency Frequency, int Interval, IReadOnlyList<DayOfWeek> Weekdays, int? MonthDay,
    DateOnly StartDate, DateOnly? EndDate, DateOnly? NextRunDate, bool IsPaused);

/// <summary>Recurring ticket templates (business-rules#Recurring tickets). Creating the tickets is the generator's job (#31).</summary>
public sealed class RecurringTaskService(
    IAppDbContext db, IAccessService access, ICurrentUser currentUser, TimeProvider time,
    IDescriptionSanitizer sanitizer, WorkspaceClock clock)
{
    public async Task<IReadOnlyList<RecurringTaskDto>> ListAsync(Guid boardId, CancellationToken ct)
    {
        await access.RequireAsync(Permission.BoardView, boardId, ct);
        var tasks = await Query().Where(r => r.BoardId == boardId).ToListAsync(ct);
        return tasks.OrderBy(t => t.IsPaused).ThenBy(t => t.NextRunDate is null).ThenBy(t => t.NextRunDate)
            .ThenBy(t => t.Title, StringComparer.CurrentCultureIgnoreCase).Select(ToDto).ToList();
    }

    public async Task<RecurringTaskDto> CreateAsync(Guid boardId, RecurringTaskInput input, CancellationToken ct)
    {
        await access.RequireAsync(Permission.RecurringManage, boardId, ct);
        var now = time.GetUtcNow();
        var task = new RecurringTask { Id = Guid.NewGuid(), BoardId = boardId, CreatedById = currentUser.UserId!.Value, CreatedAt = now };
        await ApplyAsync(task, input, isNew: true, ct);
        db.RecurringTasks.Add(task);
        await db.SaveChangesAsync(ct);
        return await ReadAsync(boardId, task.Id, ct);
    }

    /// <summary>Changes the template only: tickets it already created stay as they are. The next run is worked out again from today.</summary>
    public async Task<RecurringTaskDto> UpdateAsync(Guid boardId, Guid id, RecurringTaskInput input, CancellationToken ct)
    {
        await access.RequireAsync(Permission.RecurringManage, boardId, ct);
        var task = await db.RecurringTasks.Include(r => r.Assignees).Include(r => r.Labels)
            .SingleOrDefaultAsync(r => r.Id == id && r.BoardId == boardId, ct) ?? throw NotFound();
        await ApplyAsync(task, input, isNew: false, ct);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // Saved by someone else at the same moment (the same assignee or label added twice, or deleted).
            throw new ConflictException("RECURRING_TASK_CHANGED", "Someone else changed this recurring ticket. Open it again.");
        }
        return await ReadAsync(boardId, id, ct);
    }

    /// <summary>Paused creates nothing; resuming continues from today, without the occurrences missed meanwhile.</summary>
    public async Task<RecurringTaskDto> SetPausedAsync(Guid boardId, Guid id, bool paused, CancellationToken ct)
    {
        await access.RequireAsync(Permission.RecurringManage, boardId, ct);
        var task = await db.RecurringTasks.SingleOrDefaultAsync(r => r.Id == id && r.BoardId == boardId, ct) ?? throw NotFound();
        if (task.IsPaused != paused)
        {
            task.IsPaused = paused;
            if (!paused)
            {
                // From today, without what was missed; a next run still ahead (paused and resumed the same day) stays.
                var today = await clock.TodayAsync(ct);
                task.NextRunDate = Recurrence.NextOccurrence(task.Rule, task.NextRunDate > today ? task.NextRunDate.Value : today);
            }
            task.UpdatedAt = time.GetUtcNow();
            await db.SaveChangesAsync(ct);
        }
        return await ReadAsync(boardId, id, ct);
    }

    /// <summary>The template only: tickets it created stay.</summary>
    public async Task DeleteAsync(Guid boardId, Guid id, CancellationToken ct)
    {
        await access.RequireAsync(Permission.RecurringManage, boardId, ct);
        if (await db.RecurringTasks.Where(r => r.Id == id && r.BoardId == boardId).ExecuteDeleteAsync(ct) == 0)
            throw NotFound();
    }

    private async Task ApplyAsync(RecurringTask task, RecurringTaskInput input, bool isNew, CancellationToken ct)
    {
        var errors = new Dictionary<string, string[]>();
        var title = input.Title?.Trim() ?? "";
        if (title.Length == 0)
            errors["title"] = ["Give it a title."];
        else if (title.Length > Ticket.MaxTitleLength)
            errors["title"] = [$"At most {Ticket.MaxTitleLength} characters."];
        var description = sanitizer.Sanitize(input.Description, task.BoardId);
        if (description?.Length > Ticket.MaxDescriptionLength)
            errors["description"] = ["This description is too long."];
        if (input.Priority is { } p && !Enum.IsDefined(p))
            errors["priority"] = ["Unknown priority."];
        var weekdays = input.Frequency == RecurrenceFrequency.Weekly
            ? (input.Weekdays ?? []).Aggregate(Weekdays.None, (all, d) => Enum.IsDefined(d) ? all | Recurrence.Of(d) : all)
            : Weekdays.None;
        var rule = new RecurrenceRule(input.Frequency, input.Interval, weekdays,
            input.Frequency == RecurrenceFrequency.Monthly ? input.MonthDay : null, input.StartDate, input.EndDate);
        foreach (var (field, messages) in Recurrence.Validate(rule))
            errors[field] = messages;
        if (errors.Count > 0)
            throw new ValidationException("VALIDATION_FAILED", "Some fields are invalid.", errors);

        if (!await db.Columns.AnyAsync(c => c.Id == input.ColumnId && c.BoardId == task.BoardId, ct))
            throw new NotFoundException("COLUMN_NOT_FOUND", "Column not found.");
        var assigneeIds = input.AssigneeIds.Distinct().ToList();
        // People already on the template may stay (disabled meanwhile: the generator skips them); new ones must be assignable.
        var added = assigneeIds.Where(id => task.Assignees.All(a => a.UserId != id)).ToList();
        if (await Assignable(task.BoardId).CountAsync(u => added.Contains(u.Id), ct) != added.Count)
            throw new ValidationException("ASSIGNEE_NOT_ALLOWED", "Only members of this board and Workspace Admins can be assigned.");
        var labelIds = input.LabelIds.Distinct().ToList();
        if (await db.Labels.CountAsync(l => labelIds.Contains(l.Id) && l.BoardId == task.BoardId, ct) != labelIds.Count)
            throw new NotFoundException("LABEL_NOT_FOUND", "Label not found.");

        // A new or changed rule starts again from today; a content edit keeps the next run (today's ticket may exist).
        var reschedule = isNew || task.Rule != rule;
        task.Title = title;
        task.Description = description;
        task.ColumnId = input.ColumnId;
        task.Priority = input.Priority;
        (task.Frequency, task.Interval, task.Weekdays, task.MonthDay, task.StartDate, task.EndDate) =
            (rule.Frequency, rule.Interval, rule.Weekdays, rule.MonthDay, rule.StartDate, rule.EndDate);
        if (reschedule)
            task.NextRunDate = Recurrence.NextOccurrence(rule, await clock.TodayAsync(ct));
        task.UpdatedAt = time.GetUtcNow();

        foreach (var gone in task.Assignees.Where(a => !assigneeIds.Contains(a.UserId)).ToList())
            task.Assignees.Remove(gone);
        foreach (var id in assigneeIds.Where(id => task.Assignees.All(a => a.UserId != id)))
            task.Assignees.Add(new RecurringTaskAssignee { RecurringTaskId = task.Id, UserId = id });
        foreach (var gone in task.Labels.Where(l => !labelIds.Contains(l.LabelId)).ToList())
            task.Labels.Remove(gone);
        foreach (var id in labelIds.Where(id => task.Labels.All(l => l.LabelId != id)))
            task.Labels.Add(new RecurringTaskLabel { RecurringTaskId = task.Id, LabelId = id });
    }

    /// <summary>Workspace roles that see every board (Workspace Admin), from RolePermissions, not by name.</summary>
    private static readonly WorkspaceRole[] SeeEveryBoard = Enum.GetValues<WorkspaceRole>()
        .Where(r => RolePermissions.Grants(r, null, Permission.BoardView)).ToArray();

    private IQueryable<User> Assignable(Guid boardId) =>
        db.Users.Where(u => !u.IsDisabled
                            && (SeeEveryBoard.Contains(u.WorkspaceRole)
                                || db.BoardMembers.Any(m => m.BoardId == boardId && m.UserId == u.Id)));

    private IQueryable<RecurringTask> Query() =>
        db.RecurringTasks.AsNoTracking().Include(r => r.Assignees).ThenInclude(a => a.User).Include(r => r.Labels);

    private async Task<RecurringTaskDto> ReadAsync(Guid boardId, Guid id, CancellationToken ct) =>
        ToDto(await Query().SingleOrDefaultAsync(r => r.Id == id && r.BoardId == boardId, ct) ?? throw NotFound());

    private static RecurringTaskDto ToDto(RecurringTask t) => new(
        t.Id, t.Title, t.Description, t.ColumnId, t.Priority,
        t.Assignees.Select(a => new UserRefDto(a.UserId, a.User.DisplayName)).OrderBy(a => a.DisplayName).ToList(),
        t.Labels.Select(l => l.LabelId).ToList(),
        t.Frequency, t.Interval, Recurrence.Days(t.Weekdays), t.MonthDay, t.StartDate, t.EndDate, t.NextRunDate, t.IsPaused);

    private static NotFoundException NotFound() => new("RECURRING_TASK_NOT_FOUND", "Recurring ticket not found.");
}
