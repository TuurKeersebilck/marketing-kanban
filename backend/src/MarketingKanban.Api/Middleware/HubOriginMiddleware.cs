using MarketingKanban.Api.Contracts;
using MarketingKanban.Application.Abstractions;

namespace MarketingKanban.Api.Middleware;

/// <summary>
/// CSRF defence for the live-update hub (#35). A WebSocket upgrade is a GET that browsers send with the
/// cookie and without a CORS preflight, so the <c>X-Requested-With</c> check doesn't protect it. Browsers
/// always send <c>Origin</c> on WebSocket and cross-origin requests: one that isn't the app's own
/// (<c>APP_URL</c>) is refused. No Origin means a same-origin GET or a client that isn't a browser,
/// which can't hold a user's cookie.
/// </summary>
public sealed class HubOriginMiddleware(RequestDelegate next, AppLinks links, ILogger<HubOriginMiddleware> logger)
{
    public const string HubsPath = "/api/hubs";

    public async Task InvokeAsync(HttpContext context)
    {
        if (context.Request.Path.StartsWithSegments(HubsPath)
            && context.Request.Headers.Origin is { Count: > 0 } origin
            && !string.Equals(origin.ToString(), links.Origin, StringComparison.OrdinalIgnoreCase))
        {
            logger.LogWarning("Refused {Path} from origin {Origin}", context.Request.Path.Value, origin.ToString());
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            await context.Response.WriteAsJsonAsync(new ErrorResponse("CSRF_CHECK_FAILED",
                "This request didn't come from the app. Reload the page and try again."));
            return;
        }
        await next(context);
    }
}
