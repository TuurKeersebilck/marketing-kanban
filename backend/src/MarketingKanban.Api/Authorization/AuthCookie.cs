using System.Security.Claims;
using MarketingKanban.Application.Auth;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;

namespace MarketingKanban.Api.Authorization;

/// <summary>The auth cookie: what it holds, how it is protected, and the per-request session check.</summary>
public static class AuthCookie
{
    /// <summary>__Host-: only over HTTPS, for this exact host, path /. Can't be set by a subdomain.</summary>
    public const string Name = "__Host-mk-session";
    public const string SessionClaim = "sid";

    public static void Configure(CookieAuthenticationOptions o)
    {
        o.Cookie.Name = Name;
        o.Cookie.HttpOnly = true;
        o.Cookie.SecurePolicy = CookieSecurePolicy.Always;
        // Strict is fine for a SPA: the page load itself needs no cookie, and the API calls after it
        // are same-site. Cross-site requests never carry it, which is the CSRF protection.
        o.Cookie.SameSite = SameSiteMode.Strict;
        o.Cookie.Path = "/";
        o.ExpireTimeSpan = AuthService.SessionIdleLifetime;
        o.SlidingExpiration = true;

        // An API answers 401/403; it never redirects to a login page.
        o.Events.OnRedirectToLogin = ctx => { ctx.Response.StatusCode = StatusCodes.Status401Unauthorized; return Task.CompletedTask; };
        o.Events.OnRedirectToAccessDenied = ctx => { ctx.Response.StatusCode = StatusCodes.Status403Forbidden; return Task.CompletedTask; };
        o.Events.OnValidatePrincipal = ValidateAsync;
    }

    public static ClaimsPrincipal Principal(SignedIn signedIn) => new(new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, signedIn.UserId.ToString()),
            new Claim(SessionClaim, signedIn.SessionId.ToString()),
        ],
        CookieAuthenticationDefaults.AuthenticationScheme));

    /// <summary>Gives the browser this session. Persistent: the cookie outlives a browser restart for its sliding 14 days, like the session row.</summary>
    public static Task SignInAsync(HttpContext http, SignedIn signedIn) =>
        http.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, Principal(signedIn), new AuthenticationProperties { IsPersistent = true });

    public static Guid? SessionId(ClaimsPrincipal principal) =>
        Guid.TryParse(principal.FindFirstValue(SessionClaim), out var id) ? id : null;

    /// <summary>
    /// A cookie whose session was logged out, expired or whose user was disabled doesn't count. The browser keeps it: this may
    /// be a late request with the session from before a new password, and removing the cookie would remove the new one (#279).
    /// </summary>
    private static async Task ValidateAsync(CookieValidatePrincipalContext ctx)
    {
        var principal = ctx.Principal;
        var valid = principal is not null
            && Guid.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), out var userId)
            && SessionId(principal) is { } sessionId
            && await ctx.HttpContext.RequestServices.GetRequiredService<AuthService>()
                .IsSessionValidAsync(userId, sessionId, ctx.HttpContext.RequestAborted);

        if (!valid)
            ctx.RejectPrincipal();
    }
}
