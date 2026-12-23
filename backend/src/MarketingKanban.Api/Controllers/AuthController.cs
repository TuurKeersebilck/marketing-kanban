using System.ComponentModel.DataAnnotations;
using System.Diagnostics;
using MarketingKanban.Api.Authorization;
using MarketingKanban.Application.Auth;
using MarketingKanban.Application.Invites;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace MarketingKanban.Api.Controllers;

public sealed record LoginRequest(
    [Required, EmailAddress, MaxLength(256)] string? Email,
    [Required, MaxLength(PasswordRules.MaxLength)] string? Password);

public sealed record ForgotPasswordRequest([Required, EmailAddress, MaxLength(256)] string? Email);

public sealed record ResetPasswordRequest(
    [Required, MaxLength(100)] string? Token,
    [Required, MaxLength(PasswordRules.MaxLength)] string? Password);

public sealed record UpdateProfileRequest([Required, MaxLength(AccountService.MaxDisplayNameLength * 2)] string? DisplayName);

/// <summary>After a password change or reset: how many connected AI assistants it disconnected, so the page can say so (#178).</summary>
public sealed record PasswordChangedDto(int DisconnectedAssistants);

public sealed record ChangePasswordRequest(
    [Required, MaxLength(PasswordRules.MaxLength)] string? CurrentPassword,
    [Required, MaxLength(PasswordRules.MaxLength)] string? NewPassword);

public sealed record GoogleStartRequest(
    [Required] GoogleFlow? Flow,
    [MaxLength(100)] string? Token = null,
    // Room for the AI assistant approval page, whose address holds the assistant's whole registration. More would make
    // Google's address back too long for nginx (8 KB).
    [MaxLength(4000)] string? ReturnTo = null,
    bool ChooseAccount = false);

public sealed record GoogleStartDto(string Url);

/// <summary>Sign in and out. There is deliberately no registration endpoint: accounts come from invites.</summary>
[Route("api/auth")]
public sealed class AuthController(AuthService auth, PasswordResetService resets, AccountService account) : ApiControllerBase
{
    [HttpPost("login")]
    [AllowAnonymous]
    [ForSignInMethod(SignInMethod.Password)]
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

    /// <summary>
    /// Starts signing in with Google (#200): answers with Google's address, for the app to go to. A POST and not a
    /// link, so another site can't start it, and the token of an emailed link stays out of URLs and logs. Google
    /// sends the browser back to <see cref="GoogleSignIn.CallbackPath"/>, which the authentication handler serves.
    /// </summary>
    [HttpPost("google")]
    [AllowAnonymous]
    [ForSignInMethod(SignInMethod.Google)]
    [EnableRateLimiting(LoginRateLimit.Policy)]
    public async Task<ActionResult<GoogleStartDto>> Google(GoogleStartRequest request, [FromServices] InviteService invites, CancellationToken ct)
    {
        // A link that no longer works is refused here, before the trip to Google.
        switch (request.Flow)
        {
            case GoogleFlow.Login: break;
            case GoogleFlow.Invite: await invites.LookupAsync(request.Token ?? "", ct); break;
            case GoogleFlow.Connect: await resets.FindOpenAsync(request.Token ?? "", ct); break;
            default: throw new Domain.Exceptions.ValidationException("VALIDATION_FAILED", "Unknown sign-in flow.");
        }

        await HttpContext.ChallengeAsync(GoogleSignIn.Scheme,
            GoogleSignIn.Properties(request.Flow.Value, request.Token, request.ReturnTo, request.ChooseAccount));
        // The handler answers with a redirect, which a fetch can't follow to another site: hand over the address.
        var url = Response.Headers.Location.ToString();
        Response.Headers.Remove("Location");
        Response.StatusCode = StatusCodes.Status200OK;
        return new GoogleStartDto(url);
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

    /// <summary>
    /// A known email does more work (a token, a mail in the outbox) than an unknown one. Every answer waits until
    /// this long after the request came in, so the time taken doesn't tell either. Best effort: work that takes
    /// longer (a database under heavy load) still shows, and the per-IP rate limit keeps measuring it slow.
    /// </summary>
    public static readonly TimeSpan ForgotPasswordMinimumTime = TimeSpan.FromMilliseconds(600);

    /// <summary>Always 202, whether or not the email has an account, and never sooner than <see cref="ForgotPasswordMinimumTime"/>.</summary>
    [HttpPost("forgot-password")]
    [AllowAnonymous]
    [ForSignInMethod(SignInMethod.Password)]
    [EnableRateLimiting(LoginRateLimit.EmailLinkPolicy)]
    public Task<IActionResult> ForgotPassword(ForgotPasswordRequest request, CancellationToken ct) => RequestLinkAsync(request.Email!, ct);

    /// <summary>With Google sign-in (#200): the same, for a link that connects a Google account to an existing account.</summary>
    [HttpPost("connect-link")]
    [AllowAnonymous]
    [ForSignInMethod(SignInMethod.Google)]
    [EnableRateLimiting(LoginRateLimit.EmailLinkPolicy)]
    public Task<IActionResult> ConnectLink(ForgotPasswordRequest request, CancellationToken ct) => RequestLinkAsync(request.Email!, ct);

    private async Task<IActionResult> RequestLinkAsync(string email, CancellationToken ct)
    {
        var started = Stopwatch.GetTimestamp();
        await resets.RequestAsync(email, ct);
        var left = ForgotPasswordMinimumTime - Stopwatch.GetElapsedTime(started);
        if (left > TimeSpan.Zero)
            await Task.Delay(left, ct);
        return Accepted();
    }

    /// <summary>Sets a new password and signs out every session; the user then signs in again.</summary>
    [HttpPost("reset-password")]
    [AllowAnonymous]
    [ForSignInMethod(SignInMethod.Password)]
    [EnableRateLimiting(LoginRateLimit.EmailLinkPolicy)]
    public async Task<PasswordChangedDto> ResetPassword(ResetPasswordRequest request, CancellationToken ct) =>
        new(await resets.ResetAsync(request.Token!, request.Password!, ct));

    [HttpGet("me")]
    [Authorize]
    public async Task<ActionResult<MeDto>> Me(CancellationToken ct) => await auth.GetMeAsync(ct);

    /// <summary>Settings → Account (#87): the caller's own display name.</summary>
    [HttpPut("me")]
    [Authorize]
    public async Task<ActionResult<MeDto>> UpdateMe(UpdateProfileRequest request, CancellationToken ct)
    {
        await account.UpdateProfileAsync(request.DisplayName!, ct);
        return await auth.GetMeAsync(ct);
    }

    /// <summary>Settings → Account (#139): the caller's own profile picture.</summary>
    [HttpPut("me/avatar")]
    [Authorize]
    [RequestSizeLimit(AccountService.MaxAvatarBytes + 64 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = AccountService.MaxAvatarBytes + 64 * 1024)]
    public async Task<ActionResult<MeDto>> UploadAvatar(IFormFile? avatar, CancellationToken ct)
    {
        // Nullable: a request without the file gets our AVATAR_INVALID shape, not the framework's ProblemDetails.
        if (avatar is null) throw AccountService.AvatarInvalid("Choose a picture.");
        await using (var stream = avatar.OpenReadStream())
            await account.SetAvatarAsync(stream, avatar.Length, ct);
        return await auth.GetMeAsync(ct);
    }

    [HttpDelete("me/avatar")]
    [Authorize]
    public async Task<ActionResult<MeDto>> RemoveAvatar(CancellationToken ct)
    {
        await account.RemoveAvatarAsync(ct);
        return await auth.GetMeAsync(ct);
    }

    /// <summary>Settings → Account (#87): needs the current password; every other session is signed out.</summary>
    [HttpPost("change-password")]
    [Authorize]
    [ForSignInMethod(SignInMethod.Password)]
    [EnableRateLimiting(LoginRateLimit.Policy)]
    public async Task<PasswordChangedDto> ChangePassword(ChangePasswordRequest request, CancellationToken ct) =>
        new(await account.ChangePasswordAsync(request.CurrentPassword!, request.NewPassword!, AuthCookie.SessionId(User), ct));
}
