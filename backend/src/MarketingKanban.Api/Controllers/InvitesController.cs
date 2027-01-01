using System.ComponentModel.DataAnnotations;
using MarketingKanban.Api.Authorization;
using MarketingKanban.Application.Auth;
using MarketingKanban.Application.Invites;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Exceptions;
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

public sealed record ChangeInviteRequest(
    [Required, MaxLength(100)] string? Version,
    [Required] WorkspaceRole? WorkspaceRole,
    [Required, MaxLength(500)] IReadOnlyList<InviteBoardRequest?>? Boards);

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
            BoardsOf(request.Boards), ct);

    /// <summary>Validation doesn't look at null entries: they become a board that doesn't exist, which is refused.</summary>
    private static List<InviteBoardInput> BoardsOf(IReadOnlyList<InviteBoardRequest?>? boards) =>
        [.. (boards ?? []).Select(b => new InviteBoardInput(b?.BoardId ?? Guid.Empty, b?.Role ?? BoardRole.Member))];

    /// <summary>Not accepted yet, expired ones included (#199).</summary>
    [HttpGet("api/invites")]
    [RequiresPermission(Permission.WorkspaceManageUsers)]
    public Task<IReadOnlyList<OpenInviteDto>> List(CancellationToken ct) => invites.ListAsync(ct);

    [HttpPut("api/invites/{id:guid}")]
    [RequiresPermission(Permission.WorkspaceManageUsers)]
    public Task<OpenInviteDto> Change(Guid id, ChangeInviteRequest request, CancellationToken ct) =>
        invites.ChangeAsync(id, request.Version!, request.WorkspaceRole!.Value, BoardsOf(request.Boards), ct);

    [HttpPost("api/invites/{id:guid}/resend")]
    [RequiresPermission(Permission.WorkspaceManageUsers)]
    public Task<OpenInviteDto> Resend(Guid id, CancellationToken ct) => invites.ResendAsync(id, ct);

    [HttpDelete("api/invites/{id:guid}")]
    [RequiresPermission(Permission.WorkspaceManageUsers)]
    public async Task<IActionResult> Withdraw(Guid id, CancellationToken ct)
    {
        await invites.WithdrawAsync(id, ct);
        return NoContent();
    }

    [HttpGet("api/boards/{boardId:guid}/invites")]
    [RequiresPermission(Permission.BoardInvite)]
    public Task<IReadOnlyList<BoardInviteDto>> ListForBoard(Guid boardId, CancellationToken ct) => invites.ListForBoardAsync(boardId, ct);

    [HttpDelete("api/boards/{boardId:guid}/invites/{id:guid}")]
    [RequiresPermission(Permission.BoardInvite)]
    public async Task<IActionResult> WithdrawFromBoard(Guid boardId, Guid id, CancellationToken ct)
    {
        await invites.WithdrawFromBoardAsync(boardId, id, ct);
        return NoContent();
    }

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

    /// <summary>Creates the account with a name and password and signs it in. With a Google account, POST api/auth/google does this (#200).</summary>
    [HttpPost("api/invites/accept")]
    [AllowAnonymous]
    [EnableRateLimiting(LoginRateLimit.EmailLinkPolicy)]
    public async Task<ActionResult<MeDto>> Accept(AcceptInviteRequest request, CancellationToken ct)
    {
        var user = await invites.AcceptAsync(request.Token!, request.DisplayName!, request.Password!, ct);
        var signedIn = await auth.StartSessionAsync(user, ct) ?? throw new UnauthorizedException("UNAUTHORIZED", "You need to sign in.");
        await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, AuthCookie.Principal(signedIn),
            new AuthenticationProperties { IsPersistent = true });
        HttpContext.User = AuthCookie.Principal(signedIn);
        return await auth.GetMeAsync(ct);
    }
}
