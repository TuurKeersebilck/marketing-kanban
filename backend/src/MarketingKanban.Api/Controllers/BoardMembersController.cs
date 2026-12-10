using System.ComponentModel.DataAnnotations;
using MarketingKanban.Api.Authorization;
using MarketingKanban.Application.Boards;
using MarketingKanban.Domain.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MarketingKanban.Api.Controllers;

public sealed record ChangeBoardRoleRequest([Required] BoardRole? Role);

/// <summary>Board settings → Members. Adding someone goes through POST api/boards/{boardId}/invites.</summary>
public sealed class BoardMembersController(BoardMemberService members) : ApiControllerBase
{
    [HttpGet("api/boards/{boardId:guid}/members")]
    [RequiresPermission(Permission.BoardView)]
    public Task<IReadOnlyList<BoardMemberDto>> List(Guid boardId, CancellationToken ct) => members.ListAsync(boardId, ct);

    [HttpPut("api/boards/{boardId:guid}/members/{userId:guid}")]
    [RequiresPermission(Permission.BoardManageMembers)]
    public Task<BoardMemberDto> ChangeRole(Guid boardId, Guid userId, ChangeBoardRoleRequest request, CancellationToken ct) =>
        members.ChangeRoleAsync(boardId, userId, request.Role!.Value, ct);

    [HttpDelete("api/boards/{boardId:guid}/members/{userId:guid}")]
    [RequiresPermission(Permission.BoardManageMembers)]
    public async Task<IActionResult> Remove(Guid boardId, Guid userId, CancellationToken ct)
    {
        await members.RemoveAsync(boardId, userId, ct);
        return NoContent();
    }

    /// <summary>Scoped to people who share a board with the caller; for pickers (assignees).</summary>
    [HttpGet("api/users/lookup")]
    [Authorize]
    public Task<IReadOnlyList<UserLookupDto>> Lookup([FromQuery, MaxLength(100)] string? q, CancellationToken ct) =>
        members.LookupAsync(q, ct);
}
