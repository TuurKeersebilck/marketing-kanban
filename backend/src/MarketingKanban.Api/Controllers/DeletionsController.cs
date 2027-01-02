using System.ComponentModel.DataAnnotations;
using MarketingKanban.Api.Authorization;
using MarketingKanban.Application.Deletions;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;
using Microsoft.AspNetCore.Mvc;

namespace MarketingKanban.Api.Controllers;

/// <summary>The length only stops oversized bodies; the rules of a label, field or template name apply.</summary>
public sealed record RestoreRequest([MaxLength(CustomField.MaxNameLength * 2)] string? Name);

/// <summary>What was deleted on a board in the last 30 days (#231), for Board Admins: the Activity page.</summary>
[Route("api/boards/{boardId:guid}/deletions")]
public sealed class DeletionsController(DeletionService deletions) : ApiControllerBase
{
    /// <summary>Newest first, 50 at a time, with the filters of the Activity page: <c>before</c> + <c>beforeId</c> (deletedAt and id of the last row) for the next page.</summary>
    [HttpGet]
    [RequiresPermission(Permission.BoardManage)]
    public Task<IReadOnlyList<DeletionDto>> List(Guid boardId, [FromQuery] ActivityQuery query, CancellationToken ct,
        [FromQuery] DateTimeOffset? before = null, [FromQuery] Guid? beforeId = null) =>
        deletions.ListAsync(boardId, query.ToFilter(), before, beforeId, ct);

    /// <summary><c>name</c> only for a label, field or template whose own name is in use by now.</summary>
    [HttpPost("{deletionId:guid}/restore")]
    [RequiresPermission(Permission.BoardManage)]
    public Task<RestoredDto> Restore(Guid boardId, Guid deletionId, RestoreRequest request, CancellationToken ct) =>
        deletions.RestoreAsync(boardId, deletionId, request.Name, ct);

    /// <summary>For good, now.</summary>
    [HttpDelete("{deletionId:guid}")]
    [RequiresPermission(Permission.BoardManage)]
    public async Task<IActionResult> Remove(Guid boardId, Guid deletionId, CancellationToken ct)
    {
        await deletions.RemoveAsync(boardId, deletionId, ct);
        return NoContent();
    }
}
