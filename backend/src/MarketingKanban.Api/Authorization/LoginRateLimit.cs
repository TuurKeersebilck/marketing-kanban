using System.Security.Claims;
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
    /// <summary>Starting a trip to Google (#200), per IP. Nothing can be guessed there, and a whole office signs in or connects from one IP.</summary>
    public const string GooglePolicy = "google";
    public const int GoogleStartsPerMinute = 30;
    /// <summary>AI assistants registering and getting tokens (#156), per IP: one provider's servers sign in many people.</summary>
    public const string McpSignInPolicy = "mcp-sign-in";
    public const int McpSignInsPerMinute = 60;
    /// <summary>Calendars reading a feed (#260), per IP: one provider's servers read for many people, each a few times a day.</summary>
    public const string CalendarFeedPolicy = "calendar-feed";
    public const int CalendarReadsPerMinute = 120;
    /// <summary>Calls of one connected assistant.</summary>
    public const string McpPolicy = "mcp";
    public const int McpCallsPerMinute = 120;

    public static void Configure(RateLimiterOptions o)
    {
        static string Ip(HttpContext ctx) => ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        void PerMinute(string policy, int permits, Func<HttpContext, string> key) =>
            o.AddPolicy(policy, ctx => RateLimitPartition.GetFixedWindowLimiter(key(ctx), _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = permits,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
            }));
        PerMinute(Policy, PermitsPerMinute, Ip);
        PerMinute(EmailLinkPolicy, PermitsPerMinute, Ip);
        PerMinute(GooglePolicy, GoogleStartsPerMinute, Ip);
        PerMinute(McpSignInPolicy, McpSignInsPerMinute, Ip);
        PerMinute(CalendarFeedPolicy, CalendarReadsPerMinute, Ip);
        PerMinute(McpPolicy, McpCallsPerMinute, ctx => ctx.User.FindFirstValue(Mcp.McpTokenHandler.ConnectionClaim) ?? Ip(ctx));

        o.OnRejected = async (ctx, ct) =>
        {
            ctx.HttpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
            await ctx.HttpContext.Response.WriteAsJsonAsync(
                new ErrorResponse("TOO_MANY_ATTEMPTS", "Too many attempts. Try again in a few minutes."), ct);
        };
    }
}
