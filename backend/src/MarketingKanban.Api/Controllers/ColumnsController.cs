using System.ComponentModel.DataAnnotations;
using MarketingKanban.Api.Authorization;
using MarketingKanban.Application.Boards;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;
using Microsoft.AspNetCore.Mvc;

namespace MarketingKanban.Api.Controllers;

/// <summary>The length only stops oversized bodies; the real rule runs after trimming in ColumnService.</summary>
public sealed record ColumnRequest([Required, MaxLength(Column.MaxNameLength * 2)] string? Name, [Required] ColumnCategory? Category);

/// <summary>Null: first, right after the Backlog column.</summary>
public sealed record MoveColumnRequest(Guid? AfterId);

/// <summary>Board settings → Columns. Every action returns the whole board.</summary>
[Route("api/boards/{boardId:guid}/columns")]
public sealed class ColumnsController(ColumnService columns) : ApiControllerBase
{
    [HttpPost]
    [RequiresPermission(Permission.BoardManage)]
    public Task<BoardDto> Add(Guid boardId, ColumnRequest request, CancellationToken ct) =>
        columns.AddAsync(boardId, request.Name!, request.Category!.Value, ct);

    [HttpPut("{columnId:guid}")]
    [RequiresPermission(Permission.BoardManage)]
    public Task<BoardDto> Update(Guid boardId, Guid columnId, ColumnRequest request, CancellationToken ct) =>
        columns.UpdateAsync(boardId, columnId, request.Name!, request.Category!.Value, ct);

    [HttpPost("{columnId:guid}/move")]
    [RequiresPermission(Permission.BoardManage)]
    public Task<BoardDto> Move(Guid boardId, Guid columnId, MoveColumnRequest request, CancellationToken ct) =>
        columns.MoveAsync(boardId, columnId, request.AfterId, ct);

    [HttpDelete("{columnId:guid}")]
    [RequiresPermission(Permission.BoardManage)]
    public Task<BoardDto> Delete(Guid boardId, Guid columnId, CancellationToken ct) =>
        columns.DeleteAsync(boardId, columnId, ct);
}
