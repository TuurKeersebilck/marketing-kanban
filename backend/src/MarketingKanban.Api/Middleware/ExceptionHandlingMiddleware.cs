using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using MarketingKanban.Api.Contracts;
using MarketingKanban.Domain.Exceptions;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.Options;

namespace MarketingKanban.Api.Middleware;

/// <summary>
/// Turns exceptions into <see cref="ErrorResponse"/> bodies. Domain exceptions are expected and
/// logged as warnings with their own message; anything else is a 500 with a generic message so
/// internals never reach the client.
/// </summary>
public sealed class ExceptionHandlingMiddleware(
    RequestDelegate next,
    ILogger<ExceptionHandlingMiddleware> logger,
    IOptions<JsonOptions> jsonOptions)
{
    public const string InternalErrorCode = "INTERNAL_ERROR";

    private readonly JsonSerializerOptions _json = jsonOptions.Value.SerializerOptions;

    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await next(context);
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
        {
            // The client went away; there is nobody to answer.
            logger.LogInformation("Request {Method} {Path} was cancelled by the client",
                context.Request.Method, context.Request.Path);
        }
        catch (Exception ex)
        {
            await WriteErrorAsync(context, ex);
        }
    }

    private async Task WriteErrorAsync(HttpContext context, Exception exception)
    {
        var (status, body) = Map(exception);

        if (status >= StatusCodes.Status500InternalServerError)
            logger.LogError(exception, "Unhandled exception for {Method} {Path}",
                context.Request.Method, context.Request.Path);
        else
            logger.LogWarning("{Code} for {Method} {Path}: {Message}",
                body.Code, context.Request.Method, context.Request.Path, exception.Message);

        if (context.Response.HasStarted)
        {
            // Headers are already sent; the best we can do is log (done above).
            return;
        }

        context.Response.Clear();
        context.Response.StatusCode = status;
        await context.Response.WriteAsJsonAsync(body, _json);
    }

    internal static (int Status, ErrorResponse Body) Map(Exception exception) => exception switch
    {
        NotFoundException e => (StatusCodes.Status404NotFound, new ErrorResponse(e.Code, e.Message)),
        ValidationException e => (StatusCodes.Status400BadRequest, new ErrorResponse(e.Code, e.Message, e.Errors)),
        ConflictException e => (StatusCodes.Status409Conflict, new ErrorResponse(e.Code, e.Message)),
        ForbiddenException e => (StatusCodes.Status403Forbidden, new ErrorResponse(e.Code, e.Message)),
        UnauthorizedException e => (StatusCodes.Status401Unauthorized, new ErrorResponse(e.Code, e.Message)),
        TooManyRequestsException e => (StatusCodes.Status429TooManyRequests, new ErrorResponse(e.Code, e.Message)),
        // Safety net: a save that lost a race on a concurrency token (ticket xmin). Services that expect
        // it map it to their own code (TICKET_CHANGED); anything else is still a conflict, not a 500.
        DbUpdateConcurrencyException => (StatusCodes.Status409Conflict,
            new ErrorResponse("CONCURRENT_CHANGE", "Someone else changed this at the same moment. Reload and try again.")),
        // Kestrel's body limit (RequestSizeLimit on uploads): the file is over the limit before we see it.
        BadHttpRequestException { StatusCode: StatusCodes.Status413PayloadTooLarge } => (StatusCodes.Status413PayloadTooLarge,
            new ErrorResponse("FILE_TOO_LARGE", "Files can be at most 25 MB.")),
        BadHttpRequestException e => (e.StatusCode, new ErrorResponse("BAD_REQUEST", "The request could not be read.")),
        _ => (StatusCodes.Status500InternalServerError,
            new ErrorResponse(InternalErrorCode, "An unexpected error occurred.")),
    };
}
