using System.Threading.RateLimiting;
using MarketingKanban.Api.Contracts;
using Microsoft.AspNetCore.RateLimiting;

namespace MarketingKanban.Api.Authorization;

/// <summary>
/// Per client IP (the real IP comes from the forwarded headers). Login has its own budget; the
/// endpoints behind emailed links (invite lookup/accept, forgot/reset password) share a second
/// one, so a colleague resetting a password never uses up the office's login attempts. Failed
/// logins per email are limited separately, in LoginThrottle.
/// </summary>
public static class LoginRateLimit
{
    public const string Policy = "login";
    public const string EmailLinkPolicy = "email-link";
    public const int PermitsPerMinute = 10;

    public static void Configure(RateLimiterOptions o)
    {
        foreach (var policy in new[] { Policy, EmailLinkPolicy })
            o.AddPolicy(policy, ctx => RateLimitPartition.GetFixedWindowLimiter(
                ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = PermitsPerMinute,
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0,
                }));

        o.OnRejected = async (ctx, ct) =>
        {
            ctx.HttpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
            await ctx.HttpContext.Response.WriteAsJsonAsync(
                new ErrorResponse("TOO_MANY_ATTEMPTS", "Too many attempts. Try again in a few minutes."), ct);
        };
    }
}
