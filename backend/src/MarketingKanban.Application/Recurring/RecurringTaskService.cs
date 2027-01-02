using System.Text.Json;
using System.Text.Json.Serialization;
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
    IDescriptionSanitizer sanitizer, WorkspaceClock clock, Activity.BoardLog log, Realtime.IBoardEvents events)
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
        log.Add(boardId, BoardSubject.RecurringTicket, BoardAction.Added, task.Title);
        await db.SaveChangesAsync(ct);
        await events.BoardChangedAsync(boardId, CancellationToken.None); // someone else with the Recurring tab or Activity open
        return await ReadAsync(boardId, task.Id, ct);
    }

    /// <summary>Changes the template only: tickets it already created stay as they are. The next run is worked out again from today.</summary>
    public async Task<RecurringTaskDto> UpdateAsync(Guid boardId, Guid id, RecurringTaskInput input, CancellationToken ct)
    {
        await access.RequireAsync(Permission.RecurringManage, boardId, ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.LockBoardAsync(boardId, ct);
        var task = await db.RecurringTasks.Include(r => r.Assignees).Include(r => r.Labels)
            .SingleOrDefaultAsync(r => r.Id == id && r.BoardId == boardId, ct) ?? throw NotFound();
        var before = Snapshot.Of(task);
        await ApplyAsync(task, input, isNew: false, ct);
        await LogChangesAsync(task, before, ct);
        try
        {
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (DbUpdateException)
        {
            // Saved by someone else at the same moment (the same assignee or label added twice, or deleted).
            throw new ConflictException("RECURRING_TASK_CHANGED", "Someone else changed this recurring ticket. Open it again.");
        }
        await events.BoardChangedAsync(boardId, CancellationToken.None);
        return await ReadAsync(boardId, id, ct);
    }

    /// <summary>Paused creates nothing; resuming continues from today, without the occurrences missed meanwhile.</summary>
    public async Task<RecurringTaskDto> SetPausedAsync(Guid boardId, Guid id, bool paused, CancellationToken ct)
    {
        await access.RequireAsync(Permission.RecurringManage, boardId, ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.LockBoardAsync(boardId, ct);
        var task = await db.RecurringTasks.SingleOrDefaultAsync(r => r.Id == id && r.BoardId == boardId, ct) ?? throw NotFound();
        if (task.IsPaused != paused)
        {
            task.IsPaused = paused;
            if (!paused)
                await ContinueAsync(task, ct);
            task.UpdatedAt = time.GetUtcNow();
            log.Add(boardId, BoardSubject.RecurringTicket, paused ? BoardAction.Paused : BoardAction.Resumed, task.Title);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            await events.BoardChangedAsync(boardId, CancellationToken.None);
        }
        return await ReadAsync(boardId, id, ct);
    }

    /// <summary>The template only: tickets it created stay. A Board Admin can put it back for 30 days (#231).</summary>
    public async Task DeleteAsync(Guid boardId, Guid id, CancellationToken ct)
    {
        await access.RequireAsync(Permission.RecurringManage, boardId, ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.LockBoardAsync(boardId, ct); // a ticket being created from it is finished first
        var one = db.RecurringTasks.Where(r => r.Id == id && r.BoardId == boardId);
        var title = await one.Select(r => r.Title).SingleOrDefaultAsync(ct) ?? throw NotFound();
        var now = time.GetUtcNow();
        await one.MarkDeletedAsync(now, ct);
        log.Deleted(DeletedKind.RecurringTicket, boardId, id, title, now);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        await events.BoardChangedAsync(boardId, CancellationToken.None);
    }

    /// <summary>
    /// Puts a deleted recurring ticket back (#231). Like after a pause it goes on from today, without the tickets it would
    /// have created meanwhile. In the caller's transaction; the caller saves. Gives the column its tickets go to.
    /// </summary>
    internal async Task<string> PutBackAsync(Guid boardId, Guid id, CancellationToken ct)
    {
        var task = await db.RecurringTasks.OnlyDeleted().Include(r => r.Column).SingleOrDefaultAsync(r => r.Id == id && r.BoardId == boardId, ct)
            ?? throw NotFound();
        task.DeletedAt = null;
        task.UpdatedAt = time.GetUtcNow();
        await ContinueAsync(task, ct);
        return task.Column.Name;
    }

    /// <summary>From today, without what was missed; a next run still ahead (paused and resumed the same day) stays.</summary>
    private async Task ContinueAsync(RecurringTask task, CancellationToken ct)
    {
        var today = await clock.TodayAsync(ct);
        task.NextRunDate = Recurrence.NextOccurrence(task.Rule, task.NextRunDate > today ? task.NextRunDate.Value : today);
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

    /// <summary>What it was before an edit, for the board's Activity page.</summary>
    private sealed record Snapshot(string Title, string? Description, Guid ColumnId, TicketPriority? Priority, RecurrenceRule Rule,
        List<Guid> AssigneeIds, List<Guid> LabelIds)
    {
        public static Snapshot Of(RecurringTask t) => new(t.Title, t.Description, t.ColumnId, t.Priority, t.Rule,
            t.Assignees.Select(a => a.UserId).ToList(), t.Labels.Select(l => l.LabelId).ToList());
    }

    private async Task LogChangesAsync(RecurringTask task, Snapshot before, CancellationToken ct)
    {
        var after = Snapshot.Of(task);
        void Changed(BoardDetail detail, string? was, string? now) =>
            log.Changed(task.BoardId, BoardSubject.RecurringTicket, task.Title, detail, was, now);

        log.Renamed(task.BoardId, BoardSubject.RecurringTicket, before.Title, after.Title);
        if (before.Description != after.Description)
            log.Add(task.BoardId, BoardSubject.RecurringTicket, BoardAction.Changed, task.Title, detail: BoardDetail.Description);
        if (before.ColumnId != after.ColumnId)
        {
            var columns = await db.Columns.Where(c => c.Id == before.ColumnId || c.Id == after.ColumnId).ToDictionaryAsync(c => c.Id, c => c.Name, ct);
            Changed(BoardDetail.Column, columns.GetValueOrDefault(before.ColumnId), columns.GetValueOrDefault(after.ColumnId));
        }
        Changed(BoardDetail.Priority, before.Priority?.ToString(), after.Priority?.ToString());
        if (before.Rule with { StartDate = after.Rule.StartDate } != after.Rule)
            Changed(BoardDetail.Schedule, Json(before.Rule), Json(after.Rule));
        Changed(BoardDetail.StartDate, before.Rule.StartDate.ToString("yyyy-MM-dd"), after.Rule.StartDate.ToString("yyyy-MM-dd"));
        if (!before.AssigneeIds.ToHashSet().SetEquals(after.AssigneeIds))
        {
            var ids = before.AssigneeIds.Union(after.AssigneeIds).ToList();
            var names = await db.Users.Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.DisplayName, ct);
            log.Changed(task.BoardId, BoardSubject.RecurringTicket, task.Title, BoardDetail.Assignees,
                Names(before.AssigneeIds, names), Names(after.AssigneeIds, names), oldPeople: before.AssigneeIds, newPeople: after.AssigneeIds);
        }
        if (!before.LabelIds.ToHashSet().SetEquals(after.LabelIds))
        {
            var ids = before.LabelIds.Union(after.LabelIds).ToList();
            var names = await db.Labels.Where(l => ids.Contains(l.Id)).ToDictionaryAsync(l => l.Id, l => l.Name, ct);
            Changed(BoardDetail.Labels, Names(before.LabelIds, names), Names(after.LabelIds, names));
        }
    }

    /// <summary>The same in every line, also in one written again because someone in it was erased (#240).</summary>
    internal static string? Names(List<Guid> ids, Dictionary<Guid, string> names) =>
        ids.Count == 0 ? null : string.Join(", ", ids.Select(id => names.GetValueOrDefault(id)).Order());

    private static readonly JsonSerializerOptions RuleJson = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    /// <summary>With the names the API gives a rule: the app describes it the way it describes the recurring ticket.</summary>
    private static string Json(RecurrenceRule r) => JsonSerializer.Serialize(
        new { r.Frequency, r.Interval, Weekdays = Recurrence.Days(r.Weekdays), r.MonthDay, r.StartDate, r.EndDate }, RuleJson);

    private IQueryable<User> Assignable(Guid boardId) => Assignees.Assignable(db, boardId);

    private IQueryable<RecurringTask> Query() =>
        db.RecurringTasks.AsNoTracking().Include(r => r.Assignees).ThenInclude(a => a.User).Include(r => r.Labels);

    private async Task<RecurringTaskDto> ReadAsync(Guid boardId, Guid id, CancellationToken ct) =>
        ToDto(await Query().SingleOrDefaultAsync(r => r.Id == id && r.BoardId == boardId, ct) ?? throw NotFound());

    private static RecurringTaskDto ToDto(RecurringTask t) => new(
        t.Id, t.Title, t.Description, t.ColumnId, t.Priority,
        t.Assignees.Select(a => new UserRefDto(a.UserId, a.User.DisplayName, User.AvatarUrlOf(a.UserId, a.User.HasAvatar, a.User.AvatarVersion))).OrderBy(a => a.DisplayName).ToList(),
        t.Labels.Select(l => l.LabelId).ToList(),
        t.Frequency, t.Interval, Recurrence.Days(t.Weekdays), t.MonthDay, t.StartDate, t.EndDate, t.NextRunDate, t.IsPaused);

    private static NotFoundException NotFound() => new("RECURRING_TASK_NOT_FOUND", "Recurring ticket not found.");
}
