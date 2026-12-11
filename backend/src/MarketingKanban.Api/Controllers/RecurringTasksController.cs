using System.ComponentModel.DataAnnotations;
using MarketingKanban.Api.Authorization;
using MarketingKanban.Application.Recurring;
using MarketingKanban.Domain;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;
using Microsoft.AspNetCore.Mvc;

namespace MarketingKanban.Api.Controllers;

/// <summary>The description is Tiptap HTML, sanitized by the server; the length only stops oversized bodies.</summary>
public sealed record RecurringTaskRequest(
    [Required] string? Title,
    [MaxLength(Ticket.MaxDescriptionLength * 2)] string? Description,
    [Required] Guid? ColumnId,
    TicketPriority? Priority,
    [MaxLength(100)] IReadOnlyList<Guid>? AssigneeIds,
    [MaxLength(100)] IReadOnlyList<Guid>? LabelIds,
    [Required] RecurrenceFrequency? Frequency,
    [Required] int? Interval,
    [MaxLength(7)] IReadOnlyList<DayOfWeek>? Weekdays,
    int? MonthDay,
    [Required] DateOnly? StartDate,
    DateOnly? EndDate)
{
    public RecurringTaskInput ToInput() => new(Title!, Description, ColumnId!.Value, Priority, AssigneeIds ?? [], LabelIds ?? [],
        Frequency!.Value, Interval!.Value, Weekdays, MonthDay, StartDate!.Value, EndDate);
}

/// <summary>Recurring ticket templates (business-rules#Recurring tickets).</summary>
public sealed class RecurringTasksController(RecurringTaskService recurring) : ApiControllerBase
{
    [HttpGet("api/boards/{boardId:guid}/recurring")]
    [RequiresPermission(Permission.BoardView)]
    public Task<IReadOnlyList<RecurringTaskDto>> List(Guid boardId, CancellationToken ct) => recurring.ListAsync(boardId, ct);

    [HttpPost("api/boards/{boardId:guid}/recurring")]
    [RequiresPermission(Permission.RecurringManage)]
    public async Task<ActionResult<RecurringTaskDto>> Create(Guid boardId, RecurringTaskRequest request, CancellationToken ct)
    {
        var created = await recurring.CreateAsync(boardId, request.ToInput(), ct);
        return Created($"/api/boards/{boardId}/recurring/{created.Id}", created);
    }

    [HttpPut("api/boards/{boardId:guid}/recurring/{id:guid}")]
    [RequiresPermission(Permission.RecurringManage)]
    public Task<RecurringTaskDto> Update(Guid boardId, Guid id, RecurringTaskRequest request, CancellationToken ct) =>
        recurring.UpdateAsync(boardId, id, request.ToInput(), ct);

    [HttpPost("api/boards/{boardId:guid}/recurring/{id:guid}/pause")]
    [RequiresPermission(Permission.RecurringManage)]
    public Task<RecurringTaskDto> Pause(Guid boardId, Guid id, CancellationToken ct) => recurring.SetPausedAsync(boardId, id, true, ct);

    [HttpPost("api/boards/{boardId:guid}/recurring/{id:guid}/resume")]
    [RequiresPermission(Permission.RecurringManage)]
    public Task<RecurringTaskDto> Resume(Guid boardId, Guid id, CancellationToken ct) => recurring.SetPausedAsync(boardId, id, false, ct);

    /// <summary>The template only: tickets it created stay.</summary>
    [HttpDelete("api/boards/{boardId:guid}/recurring/{id:guid}")]
    [RequiresPermission(Permission.RecurringManage)]
    public async Task<IActionResult> Delete(Guid boardId, Guid id, CancellationToken ct)
    {
        await recurring.DeleteAsync(boardId, id, ct);
        return NoContent();
    }
}
