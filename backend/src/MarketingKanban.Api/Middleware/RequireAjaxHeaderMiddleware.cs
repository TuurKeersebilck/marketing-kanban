using MarketingKanban.Api.Contracts;

namespace MarketingKanban.Api.Middleware;

/// <summary>
/// CSRF defence next to SameSite=Strict: a request that changes something under /api must carry
/// <c>X-Requested-With</c>. A page on another origin can't add that header without a CORS
/// preflight, which this API never allows, and SameSite doesn't stop a sibling subdomain of the
/// same site (another app on the same domain) from sending the cookie. The SPA's Axios instance
/// sends it on every request. Any value passes: the protection is that the header needs a preflight
/// at all. Adding CORS that allows this header for another origin would remove that protection.
/// </summary>
public sealed class RequireAjaxHeaderMiddleware(RequestDelegate next, ILogger<RequireAjaxHeaderMiddleware> logger)
{
    public const string HeaderName = "X-Requested-With";

    public async Task InvokeAsync(HttpContext context)
    {
        var request = context.Request;
        if (request.Path.StartsWithSegments("/api") && !IsSafe(request.Method) && !request.Headers.ContainsKey(HeaderName)
            && !Mcp.McpPaths.IsCalledByAssistants(request.Path))
        {
            // Tells this 403 apart from a permission 403, e.g. when a proxy starts dropping the header.
            logger.LogWarning("Refused {Method} {Path}: no {Header} header", request.Method, request.Path.Value, HeaderName);
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            await context.Response.WriteAsJsonAsync(new ErrorResponse("CSRF_CHECK_FAILED",
                "This request didn't come from the app. Reload the page and try again."));
            return;
        }
        await next(context);
    }

    private static bool IsSafe(string method) =>
        HttpMethods.IsGet(method) || HttpMethods.IsHead(method) || HttpMethods.IsOptions(method) || HttpMethods.IsTrace(method);
}
