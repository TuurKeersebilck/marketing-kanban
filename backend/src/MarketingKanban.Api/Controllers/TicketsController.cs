using System.ComponentModel.DataAnnotations;
using MarketingKanban.Api.Authorization;
using MarketingKanban.Application.Tickets;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;
using Microsoft.AspNetCore.Mvc;

namespace MarketingKanban.Api.Controllers;

/// <summary>The length only stops oversized bodies; the real rule runs after trimming in TicketService.</summary>
public sealed record CreateTicketRequest(
    [Required] Guid? ColumnId,
    [Required, MaxLength(Ticket.MaxTitleLength * 2)] string? Title,
    DateOnly? DueDate,
    TicketPriority? Priority);

/// <summary>The whole editable state plus the version it was based on (409 TICKET_CHANGED when stale).</summary>
public sealed record UpdateTicketRequest(
    [Required, MaxLength(Ticket.MaxTitleLength * 2)] string? Title,
    /// <summary>
    /// Tiptap HTML, sanitized by the server; "" for none. The whole description each time. Required, so a
    /// client that doesn't know the field (an app tab from before #21) is refused instead of erasing it.
    /// </summary>
    [Required(AllowEmptyStrings = true), MaxLength(Ticket.MaxDescriptionLength * 2)] string? Description,
    DateOnly? DueDate,
    TicketPriority? Priority,
    [Required] uint? Version);

/// <summary>
/// BeforeId: the ticket that ends up directly above; AfterId: directly below. Both null: an empty column.
/// Lane: only on the board grouped by assignee, the lane left and the lane dropped in (null = Unassigned).
/// </summary>
public sealed record MoveTicketRequest([Required] Guid? ColumnId, Guid? BeforeId, Guid? AfterId, LaneChange? Lane = null);

/// <summary>From: the date the ticket was dragged from (409 DUE_DATE_CHANGED when it has another one by now).</summary>
public sealed record MoveDueDateRequest([Required] DateOnly? From, [Required] DateOnly? To);

/// <summary>One change to several tickets (#257). Which field goes with which action: BulkChange.</summary>
public sealed record BulkTicketsRequest([Required] IReadOnlyList<Guid>? TicketIds, [Required] BulkAction? Action,
    Guid? ColumnId = null, Guid? UserId = null, Guid? LabelId = null, TicketPriority? Priority = null, DateOnly? DueDate = null);

/// <param name="ColumnId">Where the move put them.</param>
/// <param name="Tickets">Where each was, in the order they had on the board.</param>
public sealed record MoveBackRequest([Required] Guid? ColumnId, [Required] IReadOnlyList<MovedFrom>? Tickets);

public sealed record AssignRequest([Required] Guid? UserId);

public sealed record SetReporterRequest([Required] Guid? UserId);

/// <param name="Value">Text for every type (see CustomField.TryRead); null or empty clears the field.</param>
public sealed record SetFieldRequest([MaxLength(CustomField.MaxTextLength * 2)] string? Value);

public sealed record AddLabelRequest([Required] Guid? LabelId);

public sealed record WatcherRequest([Required] Guid? UserId);

[Route("api/boards/{boardId:guid}/tickets")]
public sealed class TicketsController(TicketService tickets) : ApiControllerBase
{
    /// <summary>
    /// Active tickets in board order, or with <c>?archived=true</c> a page of archived ones (newest first;
    /// <c>beforeArchivedAt</c> + <c>beforeNumber</c> from the last row for the next page, <c>limit</c> up to 500).
    /// </summary>
    [HttpGet]
    [RequiresPermission(Permission.BoardView)]
    public Task<IReadOnlyList<TicketDto>> List(Guid boardId, CancellationToken ct, [FromQuery] bool archived = false,
        [FromQuery] DateTimeOffset? beforeArchivedAt = null, [FromQuery] int? beforeNumber = null, [FromQuery] int? limit = null) =>
        tickets.ListAsync(boardId, archived, ct, beforeArchivedAt, beforeNumber, limit);

    [HttpGet("{ticketId:guid}")]
    [RequiresPermission(Permission.BoardView)]
    public Task<TicketDto> Get(Guid boardId, Guid ticketId, CancellationToken ct) =>
        tickets.GetAsync(boardId, ticketId, ct);

    [HttpGet("number/{number:int}")]
    [RequiresPermission(Permission.BoardView)]
    public Task<TicketDto> GetByNumber(Guid boardId, int number, CancellationToken ct) =>
        tickets.GetByNumberAsync(boardId, number, ct);

    [HttpGet("{ticketId:guid}/activity")]
    [RequiresPermission(Permission.BoardView)]
    public Task<IReadOnlyList<TicketActivityDto>> Activity(Guid boardId, Guid ticketId, CancellationToken ct) =>
        tickets.ActivityAsync(boardId, ticketId, ct);

    [HttpPost]
    [RequiresPermission(Permission.TicketCreate)]
    public async Task<ActionResult<TicketDto>> Create(Guid boardId, CreateTicketRequest request, CancellationToken ct)
    {
        var ticket = await tickets.CreateAsync(boardId, request.ColumnId!.Value, request.Title!, request.DueDate, request.Priority, ct);
        return CreatedAtAction(nameof(Get), new { boardId, ticketId = ticket.Id }, ticket);
    }

    [HttpPost("{ticketId:guid}/duplicate")]
    [RequiresPermission(Permission.TicketCreate)]
    public async Task<ActionResult<TicketDto>> Duplicate(Guid boardId, Guid ticketId, CancellationToken ct)
    {
        var copy = await tickets.DuplicateAsync(boardId, ticketId, ct);
        return CreatedAtAction(nameof(Get), new { boardId, ticketId = copy.Id }, copy);
    }

    [HttpPut("{ticketId:guid}")]
    [RequiresPermission(Permission.TicketEdit)]
    public Task<TicketDto> Update(Guid boardId, Guid ticketId, UpdateTicketRequest request, CancellationToken ct) =>
        tickets.UpdateAsync(boardId, ticketId, request.Title!, request.Description, request.DueDate, request.Priority, request.Version!.Value, ct);

    [HttpPost("{ticketId:guid}/move")]
    [RequiresPermission(Permission.TicketEdit)]
    public Task<TicketDto> Move(Guid boardId, Guid ticketId, MoveTicketRequest request, CancellationToken ct) =>
        tickets.MoveAsync(boardId, ticketId, request.ColumnId!.Value, request.BeforeId, request.AfterId, ct, request.Lane);

    /// <summary>Only the due date, for a drag on the calendar (#256).</summary>
    [HttpPut("{ticketId:guid}/due-date")]
    [RequiresPermission(Permission.TicketEdit)]
    public Task<TicketDto> MoveDueDate(Guid boardId, Guid ticketId, MoveDueDateRequest request, CancellationToken ct) =>
        tickets.MoveDueDateAsync(boardId, ticketId, request.From!.Value, request.To!.Value, ct);

    [HttpPost("bulk")]
    [RequiresPermission(Permission.TicketEdit)]
    public Task<BulkResultDto> ChangeMany(Guid boardId, BulkTicketsRequest request, CancellationToken ct) =>
        tickets.ChangeManyAsync(boardId, request.TicketIds!,
            new BulkChange(request.Action!.Value, request.ColumnId, request.UserId, request.LabelId, request.Priority, request.DueDate), ct);

    /// <summary>The Undo of a move of several tickets.</summary>
    [HttpPost("bulk/move-back")]
    [RequiresPermission(Permission.TicketEdit)]
    public Task<BulkResultDto> MoveManyBack(Guid boardId, MoveBackRequest request, CancellationToken ct) =>
        tickets.MoveManyBackAsync(boardId, request.ColumnId!.Value, request.Tickets!, ct);

    /// <summary>Board members and Workspace Admins, enabled ones only: who the pickers offer.</summary>
    [HttpGet("~/api/boards/{boardId:guid}/assignable-users")]
    [RequiresPermission(Permission.BoardView)]
    public Task<IReadOnlyList<UserRefDto>> Assignable(Guid boardId, CancellationToken ct) =>
        tickets.AssignableAsync(boardId, ct);

    [HttpPost("{ticketId:guid}/assignees")]
    [RequiresPermission(Permission.TicketEdit)]
    public Task<TicketDto> Assign(Guid boardId, Guid ticketId, AssignRequest request, CancellationToken ct) =>
        tickets.AssignAsync(boardId, ticketId, request.UserId!.Value, ct);

    [HttpPut("{ticketId:guid}/reporter")]
    [RequiresPermission(Permission.TicketEdit)]
    public Task<TicketDto> SetReporter(Guid boardId, Guid ticketId, SetReporterRequest request, CancellationToken ct) =>
        tickets.SetReporterAsync(boardId, ticketId, request.UserId!.Value, ct);

    [HttpPut("{ticketId:guid}/fields/{fieldId:guid}")]
    [RequiresPermission(Permission.TicketEdit)]
    public Task<TicketDto> SetField(Guid boardId, Guid ticketId, Guid fieldId, SetFieldRequest request, CancellationToken ct) =>
        tickets.SetFieldAsync(boardId, ticketId, fieldId, request.Value, ct);

    [HttpPost("{ticketId:guid}/labels")]
    [RequiresPermission(Permission.TicketEdit)]
    public Task<TicketDto> AddLabel(Guid boardId, Guid ticketId, AddLabelRequest request, CancellationToken ct) =>
        tickets.AddLabelAsync(boardId, ticketId, request.LabelId!.Value, ct);

    [HttpDelete("{ticketId:guid}/labels/{labelId:guid}")]
    [RequiresPermission(Permission.TicketEdit)]
    public Task<TicketDto> RemoveLabel(Guid boardId, Guid ticketId, Guid labelId, CancellationToken ct) =>
        tickets.RemoveLabelAsync(boardId, ticketId, labelId, ct);

    [HttpDelete("{ticketId:guid}/assignees/{userId:guid}")]
    [RequiresPermission(Permission.TicketEdit)]
    public Task<TicketDto> Unassign(Guid boardId, Guid ticketId, Guid userId, CancellationToken ct) =>
        tickets.UnassignAsync(boardId, ticketId, userId, ct);

    /// <summary>Anyone on the board adds watchers, themselves included (who can be assigned can watch).</summary>
    [HttpPost("{ticketId:guid}/watchers")]
    [RequiresPermission(Permission.TicketWatch)]
    public Task<TicketDto> AddWatcher(Guid boardId, Guid ticketId, WatcherRequest request, CancellationToken ct) =>
        tickets.AddWatcherAsync(boardId, ticketId, request.UserId!.Value, ct);

    [HttpDelete("{ticketId:guid}/watchers/{userId:guid}")]
    [RequiresPermission(Permission.TicketWatch)]
    public Task<TicketDto> RemoveWatcher(Guid boardId, Guid ticketId, Guid userId, CancellationToken ct) =>
        tickets.RemoveWatcherAsync(boardId, ticketId, userId, ct);

    [HttpPost("{ticketId:guid}/move-to-board")]
    [RequiresPermission(Permission.TicketEdit)]
    public Task<TicketDto> MoveToBoard(Guid boardId, Guid ticketId, CancellationToken ct) =>
        tickets.MoveToBoardAsync(boardId, ticketId, ct);

    [HttpPost("{ticketId:guid}/archive")]
    [RequiresPermission(Permission.TicketEdit)]
    public Task<TicketDto> Archive(Guid boardId, Guid ticketId, CancellationToken ct) =>
        tickets.SetArchivedAsync(boardId, ticketId, true, ct);

    [HttpPost("{ticketId:guid}/restore")]
    [RequiresPermission(Permission.TicketEdit)]
    public Task<TicketDto> Restore(Guid boardId, Guid ticketId, CancellationToken ct, [FromQuery] bool inPlace = false) =>
        tickets.SetArchivedAsync(boardId, ticketId, false, ct, inPlace);

    [HttpDelete("{ticketId:guid}")]
    [RequiresPermission(Permission.TicketDelete)]
    public async Task<IActionResult> Delete(Guid boardId, Guid ticketId, CancellationToken ct)
    {
        await tickets.DeleteAsync(boardId, ticketId, ct);
        return NoContent();
    }
}
