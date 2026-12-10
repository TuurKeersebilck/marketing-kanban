using MarketingKanban.Api.Contracts;

namespace MarketingKanban.Api.Middleware;

/// <summary>
/// CSRF defence next to SameSite=Strict: a request that changes something under /api must carry
/// <c>X-Requested-With</c>. A page on another origin can't add that header without a CORS
/// preflight, which this API never allows, and SameSite doesn't stop a sibling subdomain of the
/// same site (another app on the same domain) from sending the cookie. The SPA's Axios instance
/// sends it on every request.
/// </summary>
public sealed class RequireAjaxHeaderMiddleware(RequestDelegate next)
{
    public const string HeaderName = "X-Requested-With";

    public async Task InvokeAsync(HttpContext context)
    {
        var request = context.Request;
        if (request.Path.StartsWithSegments("/api") && !IsSafe(request.Method) && !request.Headers.ContainsKey(HeaderName))
        {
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
