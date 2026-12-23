using System.ComponentModel.DataAnnotations;
using MarketingKanban.Api.Authorization;
using MarketingKanban.Application.Auth;
using MarketingKanban.Application.Invites;
using MarketingKanban.Domain.Authorization;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace MarketingKanban.Api.Controllers;

public sealed record InviteToWorkspaceRequest(
    [Required, EmailAddress, MaxLength(256)] string? Email,
    WorkspaceRole WorkspaceRole = WorkspaceRole.Member,
    [MaxLength(500)] IReadOnlyList<InviteBoardRequest?>? Boards = null);

public sealed record InviteBoardRequest([Required] Guid? BoardId, [Required] BoardRole? Role);

public sealed record InviteToBoardRequest(
    [Required, EmailAddress, MaxLength(256)] string? Email,
    [Required] BoardRole? Role);

public sealed record InviteTokenRequest([Required, MaxLength(100)] string? Token);

public sealed record AcceptInviteRequest(
    [Required, MaxLength(100)] string? Token,
    [Required, MaxLength(100)] string? DisplayName,
    [Required, MaxLength(PasswordRules.MaxLength)] string? Password);

public sealed class InvitesController(InviteService invites, AuthService auth) : ApiControllerBase
{
    [HttpPost("api/invites")]
    [RequiresPermission(Permission.WorkspaceManageUsers)]
    public Task<InviteResult> InviteToWorkspace(InviteToWorkspaceRequest request, CancellationToken ct) =>
        invites.InviteToWorkspaceAsync(request.Email!, request.WorkspaceRole,
            // Validation doesn't look at null entries: they become a board that doesn't exist, which is refused.
            [.. (request.Boards ?? []).Select(b => new InviteBoardInput(b?.BoardId ?? Guid.Empty, b?.Role ?? BoardRole.Member))], ct);

    [HttpPost("api/boards/{boardId:guid}/invites")]
    [RequiresPermission(Permission.BoardInvite)]
    public Task<InviteResult> InviteToBoard(Guid boardId, InviteToBoardRequest request, CancellationToken ct) =>
        invites.InviteToBoardAsync(boardId, request.Email!, request.Role!.Value, ct);

    /// <summary>What the accept page shows. The token travels in the body, never in a URL.</summary>
    [HttpPost("api/invites/lookup")]
    [AllowAnonymous]
    [EnableRateLimiting(LoginRateLimit.EmailLinkPolicy)]
    public Task<InviteDetails> Lookup(InviteTokenRequest request, CancellationToken ct) =>
        invites.LookupAsync(request.Token!, ct);

    /// <summary>Creates the account and signs it in. With Google sign-in, POST api/auth/google does this instead (#200).</summary>
    [HttpPost("api/invites/accept")]
    [AllowAnonymous]
    [ForSignInMethod(SignInMethod.Password)]
    [EnableRateLimiting(LoginRateLimit.EmailLinkPolicy)]
    public async Task<ActionResult<MeDto>> Accept(AcceptInviteRequest request, CancellationToken ct)
    {
        var userId = await invites.AcceptAsync(request.Token!, request.DisplayName!, request.Password!, ct);
        var signedIn = await auth.StartSessionAsync(userId, ct);
        await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, AuthCookie.Principal(signedIn),
            new AuthenticationProperties { IsPersistent = true });
        HttpContext.User = AuthCookie.Principal(signedIn);
        return await auth.GetMeAsync(ct);
    }
}
