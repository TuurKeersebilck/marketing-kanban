using System.Threading.RateLimiting;
using MarketingKanban.Api.Authorization;
using MarketingKanban.Application.Abstractions;

namespace MarketingKanban.Api.Middleware;

/// <summary>
/// Limits Google's way back per client IP (#200). The authentication handler answers it before the normal rate
/// limiter runs (which needs to know the caller), and every try with a valid state asks Google something: repeating
/// one could get the whole installation throttled there. Twice the limit on starting, so real sign-ins never reach it.
/// </summary>
public sealed class GoogleCallbackLimitMiddleware(RequestDelegate next, AppLinks links) : IDisposable
{
    public const int PermitsPerMinute = 2 * LoginRateLimit.GoogleStartsPerMinute;

    private readonly PartitionedRateLimiter<HttpContext> _limiter = PartitionedRateLimiter.Create<HttpContext, string>(ctx =>
        RateLimitPartition.GetFixedWindowLimiter(ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions { PermitLimit = PermitsPerMinute, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));

    public async Task InvokeAsync(HttpContext context)
    {
        if (context.Request.Path.Equals(GoogleSignIn.CallbackPath))
        {
            using var lease = _limiter.AttemptAcquire(context);
            if (!lease.IsAcquired)
            {
                context.Response.Headers.CacheControl = "no-store";
                context.Response.Redirect(links.Absolute("/login?error=TOO_MANY_ATTEMPTS"));
                return;
            }
        }
        await next(context);
    }

    public void Dispose() => _limiter.Dispose();
}
