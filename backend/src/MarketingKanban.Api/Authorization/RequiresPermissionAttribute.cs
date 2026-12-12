using MarketingKanban.Domain.Authorization;
using Microsoft.AspNetCore.Authorization;

namespace MarketingKanban.Api.Authorization;

/// <summary>
/// Declares the permission an action needs. It also counts as [Authorize] (signed in). The check
/// itself happens in the service, through IAccessService, because the board often isn't in the URL
/// (e.g. /api/tickets/{id}). <see cref="PermissionDeclarationFilter"/> fails the request when the
/// action succeeds without the service having required this permission, so the declaration (and
/// the authorization contract built from it) can't drift from the real check.
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
public sealed class RequiresPermissionAttribute(Permission permission) : AuthorizeAttribute
{
    public Permission Permission { get; } = permission;
}
