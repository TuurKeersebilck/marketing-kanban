using System.ComponentModel.DataAnnotations;
using MarketingKanban.Api.Authorization;
using MarketingKanban.Application.Auth;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace MarketingKanban.Api.Controllers;

public sealed record LoginRequest(
    [Required, EmailAddress, MaxLength(256)] string? Email,
    [Required, MaxLength(PasswordRules.MaxLength)] string? Password);

/// <summary>Sign in and out. There is deliberately no registration endpoint: accounts come from invites.</summary>
[Route("api/auth")]
public sealed class AuthController(AuthService auth) : ApiControllerBase
{
    [HttpPost("login")]
    [AllowAnonymous]
    [EnableRateLimiting(LoginRateLimit.Policy)]
    public async Task<ActionResult<MeDto>> Login(LoginRequest request, CancellationToken ct)
    {
        var signedIn = await auth.LoginAsync(request.Email!, request.Password!, ct);
        // Persistent: the cookie outlives a browser restart for its sliding 14 days, like the session row.
        await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, AuthCookie.Principal(signedIn),
            new AuthenticationProperties { IsPersistent = true });

        // The new cookie only arrives with the next request; read the profile for this user directly.
        HttpContext.User = AuthCookie.Principal(signedIn);
        return await auth.GetMeAsync(ct);
    }

    [HttpPost("logout")]
    [AllowAnonymous]
    public async Task<IActionResult> Logout(CancellationToken ct)
    {
        if (AuthCookie.SessionId(User) is { } sessionId)
            await auth.LogoutAsync(sessionId, ct);
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return NoContent();
    }

    [HttpGet("me")]
    [Authorize]
    public async Task<ActionResult<MeDto>> Me(CancellationToken ct) => await auth.GetMeAsync(ct);
}
