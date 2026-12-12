using MarketingKanban.Api.Contracts;

namespace MarketingKanban.Api.Middleware;

/// <summary>
/// Gives bodiless error status codes under /api the standard <see cref="ErrorResponse"/> shape.
/// Runs from UseStatusCodePages, which only fires when nothing has written a body yet.
/// </summary>
public static class ApiStatusCodeResponses
{
    public static Task WriteAsync(HttpContext context)
    {
        if (!context.Request.Path.StartsWithSegments("/api"))
            return Task.CompletedTask;

        var body = context.Response.StatusCode switch
        {
            StatusCodes.Status401Unauthorized => new ErrorResponse("UNAUTHORIZED", "You need to sign in."),
            StatusCodes.Status403Forbidden => new ErrorResponse("FORBIDDEN", "You don't have permission to do this."),
            StatusCodes.Status404NotFound => new ErrorResponse("NOT_FOUND", "This endpoint does not exist."),
            StatusCodes.Status405MethodNotAllowed => new ErrorResponse("METHOD_NOT_ALLOWED", "This endpoint does not support this method."),
            StatusCodes.Status415UnsupportedMediaType => new ErrorResponse("UNSUPPORTED_MEDIA_TYPE", "Send the request body as JSON."),
            _ => null,
        };

        return body is null ? Task.CompletedTask : context.Response.WriteAsJsonAsync(body);
    }
}
