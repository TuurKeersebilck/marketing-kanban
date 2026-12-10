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

[Route("api/boards")]
public sealed class BoardsController(BoardService boards) : ApiControllerBase
{
    /// <summary>The boards the caller can see (any signed-in user: the list itself is scoped).</summary>
    [HttpGet]
    [Authorize]
    public Task<IReadOnlyList<BoardSummaryDto>> List(CancellationToken ct) => boards.ListAsync(ct);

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

    [HttpPost("{boardId:guid}/archive")]
    [RequiresPermission(Permission.BoardArchive)]
    public Task<BoardDto> Archive(Guid boardId, CancellationToken ct) => boards.SetArchivedAsync(boardId, true, ct);

    [HttpPost("{boardId:guid}/restore")]
    [RequiresPermission(Permission.BoardArchive)]
    public Task<BoardDto> Restore(Guid boardId, CancellationToken ct) => boards.SetArchivedAsync(boardId, false, ct);
}
