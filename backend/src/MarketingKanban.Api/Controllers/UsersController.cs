using System.ComponentModel.DataAnnotations;
using MarketingKanban.Api.Authorization;
using MarketingKanban.Application.Users;
using MarketingKanban.Domain.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace MarketingKanban.Api.Controllers;

public sealed record ChangeWorkspaceRoleRequest([Required] WorkspaceRole? Role);

/// <summary>WithdrawInvites: the invitations this person sent that still work, too (#233).</summary>
public sealed record DisableUserRequest(bool WithdrawInvites = false);

/// <summary>Settings → Users. Inviting goes through POST /api/invites.</summary>
[Route("api/users")]
public sealed class UsersController(UserManagementService users, UserErasureService erasure) : ApiControllerBase
{
    [HttpGet]
    [RequiresPermission(Permission.WorkspaceManageUsers)]
    public Task<IReadOnlyList<UserDto>> List(CancellationToken ct) => users.ListAsync(ct);

    [HttpPut("{userId:guid}/role")]
    [RequiresPermission(Permission.WorkspaceManageUsers)]
    public Task<UserDto> ChangeRole(Guid userId, ChangeWorkspaceRoleRequest request, CancellationToken ct) =>
        users.ChangeRoleAsync(userId, request.Role!.Value, ct);

    [HttpPost("{userId:guid}/disable")]
    [RequiresPermission(Permission.WorkspaceManageUsers)]
    public Task<UserDto> Disable(Guid userId, [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] DisableUserRequest? request, CancellationToken ct) =>
        users.DisableAsync(userId, request?.WithdrawInvites ?? false, ct);

    [HttpPost("{userId:guid}/enable")]
    [RequiresPermission(Permission.WorkspaceManageUsers)]
    public Task<UserDto> Enable(Guid userId, CancellationToken ct) => users.EnableAsync(userId, ct);

    /// <summary>Their personal data, for good (#240). Only of a disabled account.</summary>
    [HttpPost("{userId:guid}/erase")]
    [RequiresPermission(Permission.WorkspaceManageUsers)]
    public async Task<IActionResult> Erase(Guid userId, CancellationToken ct)
    {
        await erasure.EraseAsync(userId, ct);
        return NoContent();
    }
}
