using System.ComponentModel.DataAnnotations;
using MarketingKanban.Api.Authorization;
using MarketingKanban.Application.Boards;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;
using Microsoft.AspNetCore.Mvc;

namespace MarketingKanban.Api.Controllers;

/// <summary>The lengths only stop oversized bodies; the real rules are in SavedFilterService.</summary>
public sealed record SaveFilterRequest(
    [Required, MaxLength(SavedFilter.MaxNameLength * 2)] string? Name,
    [Required, MaxLength(SavedFilter.MaxQueryLength)] string? Query);

/// <summary>What is left out stays as it is.</summary>
public sealed record ChangeFilterRequest(
    [MaxLength(SavedFilter.MaxNameLength * 2)] string? Name,
    [MaxLength(SavedFilter.MaxQueryLength)] string? Query);

/// <summary>The caller's own saved filters on a board (#261); never anyone else's.</summary>
[Route("api/boards/{boardId:guid}/saved-filters")]
public sealed class SavedFiltersController(SavedFilterService filters) : ApiControllerBase
{
    [HttpGet]
    [RequiresPermission(Permission.BoardView)]
    public Task<IReadOnlyList<SavedFilterDto>> List(Guid boardId, CancellationToken ct) => filters.ListAsync(boardId, ct);

    [HttpPost]
    [RequiresPermission(Permission.BoardView)]
    public async Task<ActionResult<SavedFilterDto>> Create(Guid boardId, SaveFilterRequest request, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await filters.CreateAsync(boardId, request.Name!, request.Query!, ct));

    [HttpPut("{filterId:guid}")]
    [RequiresPermission(Permission.BoardView)]
    public Task<SavedFilterDto> Update(Guid boardId, Guid filterId, ChangeFilterRequest request, CancellationToken ct) =>
        filters.UpdateAsync(boardId, filterId, request.Name, request.Query, ct);

    [HttpDelete("{filterId:guid}")]
    [RequiresPermission(Permission.BoardView)]
    public async Task<IActionResult> Delete(Guid boardId, Guid filterId, CancellationToken ct)
    {
        await filters.DeleteAsync(boardId, filterId, ct);
        return NoContent();
    }
}
