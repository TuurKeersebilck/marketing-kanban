using System.ComponentModel.DataAnnotations;
using MarketingKanban.Api.Authorization;
using MarketingKanban.Application.Users;
using MarketingKanban.Domain.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MarketingKanban.Api.Controllers;

public sealed record ChangeWorkspaceRoleRequest([Required] WorkspaceRole? Role);

/// <summary>Settings → Users. Inviting goes through POST /api/invites.</summary>
[Route("api/users")]
public sealed class UsersController(UserManagementService users) : ApiControllerBase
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
    public Task<UserDto> Disable(Guid userId, CancellationToken ct) => users.SetDisabledAsync(userId, true, ct);

    [HttpPost("{userId:guid}/enable")]
    [RequiresPermission(Permission.WorkspaceManageUsers)]
    public Task<UserDto> Enable(Guid userId, CancellationToken ct) => users.SetDisabledAsync(userId, false, ct);
}
