using System.ComponentModel.DataAnnotations;
using MarketingKanban.Api.Authorization;
using MarketingKanban.Application.Comments;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;
using Microsoft.AspNetCore.Mvc;

namespace MarketingKanban.Api.Controllers;

/// <summary>Tiptap HTML, sanitized by the server. The length only stops oversized bodies; the real limit applies after cleaning.</summary>
public sealed record CommentRequest([Required, MaxLength(Comment.MaxBodyLength * 2)] string? Body);

/// <summary>Comments on tickets (business-rules#Comments).</summary>
public sealed class CommentsController(CommentService comments) : ApiControllerBase
{
    [HttpGet("api/boards/{boardId:guid}/tickets/{ticketId:guid}/comments")]
    [RequiresPermission(Permission.BoardView)]
    public Task<IReadOnlyList<CommentDto>> List(Guid boardId, Guid ticketId, CancellationToken ct) =>
        comments.ListAsync(boardId, ticketId, ct);

    [HttpPost("api/boards/{boardId:guid}/tickets/{ticketId:guid}/comments")]
    [RequiresPermission(Permission.TicketComment)]
    public async Task<ActionResult<CommentDto>> Add(Guid boardId, Guid ticketId, CommentRequest request, CancellationToken ct)
    {
        var created = await comments.AddAsync(boardId, ticketId, request.Body!, ct);
        return Created($"/api/boards/{boardId}/comments/{created.Id}", created);
    }

    /// <summary>Its author only (403 COMMENT_NOT_YOURS otherwise).</summary>
    [HttpPut("api/boards/{boardId:guid}/comments/{commentId:guid}")]
    [RequiresPermission(Permission.TicketComment)]
    public Task<CommentDto> Edit(Guid boardId, Guid commentId, CommentRequest request, CancellationToken ct) =>
        comments.EditAsync(boardId, commentId, request.Body!, ct);

    /// <summary>Its author, or anyone with CommentDeleteAny (Board Admins).</summary>
    [HttpDelete("api/boards/{boardId:guid}/comments/{commentId:guid}")]
    [RequiresPermission(Permission.TicketComment)]
    public async Task<IActionResult> Delete(Guid boardId, Guid commentId, CancellationToken ct)
    {
        await comments.DeleteAsync(boardId, commentId, ct);
        return NoContent();
    }
}
