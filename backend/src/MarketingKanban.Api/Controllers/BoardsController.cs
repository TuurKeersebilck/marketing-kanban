using System.ComponentModel.DataAnnotations;
using MarketingKanban.Api.Authorization;
using MarketingKanban.Application.Boards;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MarketingKanban.Api.Controllers;

/// <summary>The lengths here only stop oversized bodies; the real rules run after trimming in BoardService.</summary>
public sealed record BoardRequest(
    [Required, MaxLength(Board.MaxNameLength * 2)] string? Name,
    [Required, MaxLength(64)] string? Prefix);

/// <param name="Days">1 to 365, or null to switch it off.</param>
public sealed record AutoArchiveRequest(int? Days);

/// <param name="Fields">Every field in the new order; empty for the default.</param>
public sealed record ArrangeFieldsRequest([Required, MaxLength(100)] IReadOnlyList<ArrangedField?>? Fields);

public sealed record ArrangedField([Required, MaxLength(50)] string? Key, bool IsHidden);

[Route("api/boards")]
public sealed class BoardsController(BoardService boards, AutoArchiveService autoArchive, BoardFieldService fields) : ApiControllerBase
{
    /// <summary>The boards the caller can see (any signed-in user: the list itself is scoped).</summary>
    [HttpGet]
    [Authorize]
    public Task<IReadOnlyList<BoardSummaryDto>> List(CancellationToken ct) => boards.ListAsync(ct);

    /// <summary>Home (#86): the caller's live boards with ticket counts, scoped like the list.</summary>
    [HttpGet("overview")]
    [Authorize]
    public Task<IReadOnlyList<BoardOverviewDto>> Overview(CancellationToken ct) => boards.OverviewAsync(ct);

    [HttpGet("{boardId:guid}")]
    [RequiresPermission(Permission.BoardView)]
    public Task<BoardDto> Get(Guid boardId, CancellationToken ct) => boards.GetAsync(boardId, ct);

    [HttpPost]
    [RequiresPermission(Permission.BoardCreate)]
    public async Task<ActionResult<BoardDto>> Create(BoardRequest request, CancellationToken ct)
    {
        var board = await boards.CreateAsync(request.Name!, request.Prefix!, ct);
        return CreatedAtAction(nameof(Get), new { boardId = board.Id }, board);
    }

    [HttpPut("{boardId:guid}")]
    [RequiresPermission(Permission.BoardManage)]
    public Task<BoardDto> Update(Guid boardId, BoardRequest request, CancellationToken ct) =>
        boards.UpdateAsync(boardId, request.Name!, request.Prefix!, ct);

    /// <summary>The setting, and how many tickets a run would archive now (with <paramref name="days"/>: a preview for the form).</summary>
    [HttpGet("{boardId:guid}/auto-archive")]
    [RequiresPermission(Permission.BoardManage)]
    public Task<AutoArchiveDto> GetAutoArchive(Guid boardId, [FromQuery] int? days, CancellationToken ct) =>
        autoArchive.GetAsync(boardId, days, ct);

    [HttpPut("{boardId:guid}/auto-archive")]
    [RequiresPermission(Permission.BoardManage)]
    public Task<AutoArchiveDto> SetAutoArchive(Guid boardId, AutoArchiveRequest request, CancellationToken ct) =>
        autoArchive.SetAsync(boardId, request.Days, ct);

    /// <summary>The order of the ticket panel's properties and which ones show, for everyone on the board (#196).</summary>
    [HttpPut("{boardId:guid}/fields")]
    [RequiresPermission(Permission.BoardManage)]
    public Task<BoardDto> ArrangeFields(Guid boardId, ArrangeFieldsRequest request, CancellationToken ct) =>
        fields.ArrangeAsync(boardId, [.. request.Fields!.Select(f => new BoardFieldDto(f?.Key ?? "", f?.IsHidden ?? false))], ct);

    [HttpPost("{boardId:guid}/archive")]
    [RequiresPermission(Permission.BoardArchive)]
    public Task<BoardDto> Archive(Guid boardId, CancellationToken ct) => boards.SetArchivedAsync(boardId, true, ct);

    [HttpPost("{boardId:guid}/restore")]
    [RequiresPermission(Permission.BoardArchive)]
    public Task<BoardDto> Restore(Guid boardId, CancellationToken ct) => boards.SetArchivedAsync(boardId, false, ct);

    /// <summary>For good, with everything on it; only an archived board (#172).</summary>
    [HttpDelete("{boardId:guid}")]
    [RequiresPermission(Permission.BoardDelete)]
    public async Task<IActionResult> Delete(Guid boardId, CancellationToken ct)
    {
        await boards.DeleteAsync(boardId, ct);
        return NoContent();
    }
}
