using System.Text.Json;
using System.Text.Json.Serialization;
using MarketingKanban.Api.Middleware;
using MarketingKanban.Domain.Exceptions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace MarketingKanban.Tests.Api;

public class ExceptionHandlingMiddlewareTests
{
    [Theory]
    [MemberData(nameof(DomainExceptions))]
    public async Task Domain_exception_maps_to_its_status_code_and_message(Exception exception, int expectedStatus, string expectedCode)
    {
        var (status, body) = await InvokeThrowing(exception);

        Assert.Equal(expectedStatus, status);
        Assert.Equal(expectedCode, body.GetProperty("code").GetString());
        Assert.Equal(exception.Message, body.GetProperty("message").GetString());
    }

    public static TheoryData<Exception, int, string> DomainExceptions() => new()
    {
        { new NotFoundException("TICKET_NOT_FOUND", "Ticket not found."), 404, "TICKET_NOT_FOUND" },
        { new ValidationException("TITLE_REQUIRED", "Title is required."), 400, "TITLE_REQUIRED" },
        { new ConflictException("TICKET_STALE", "Someone else changed this ticket."), 409, "TICKET_STALE" },
        { new ForbiddenException("NOT_BOARD_ADMIN", "Only board admins can do this."), 403, "NOT_BOARD_ADMIN" },
    };

    [Fact]
    public async Task Validation_exception_includes_field_errors()
    {
        var errors = new Dictionary<string, string[]> { ["prefix"] = ["Use 2 to 6 uppercase letters."] };

        var (_, body) = await InvokeThrowing(new ValidationException("INVALID_PREFIX", "Invalid prefix.", errors));

        var prefixErrors = body.GetProperty("errors").GetProperty("prefix");
        Assert.Equal("Use 2 to 6 uppercase letters.", prefixErrors[0].GetString());
    }

    [Fact]
    public async Task Errors_property_is_omitted_when_there_are_none()
    {
        var (_, body) = await InvokeThrowing(new NotFoundException("BOARD_NOT_FOUND", "Board not found."));

        Assert.False(body.TryGetProperty("errors", out _));
    }

    [Fact]
    public async Task Unexpected_exception_returns_500_without_leaking_its_message()
    {
        var (status, body) = await InvokeThrowing(new InvalidOperationException("connection string Password=secret"));

        Assert.Equal(500, status);
        Assert.Equal(ExceptionHandlingMiddleware.InternalErrorCode, body.GetProperty("code").GetString());
        Assert.DoesNotContain("secret", body.GetRawText());
    }

    [Fact]
    public async Task Client_cancellation_writes_no_error_body()
    {
        using var cts = new CancellationTokenSource();
        var context = NewContext();
        context.RequestAborted = cts.Token;
        await cts.CancelAsync();

        var middleware = NewMiddleware(_ => throw new OperationCanceledException(cts.Token));
        await middleware.InvokeAsync(context);

        Assert.Equal(0, context.Response.Body.Length);
    }

    [Fact]
    public async Task Successful_request_passes_through_untouched()
    {
        var context = NewContext();
        var middleware = NewMiddleware(ctx => { ctx.Response.StatusCode = 204; return Task.CompletedTask; });

        await middleware.InvokeAsync(context);

        Assert.Equal(204, context.Response.StatusCode);
        Assert.Equal(0, context.Response.Body.Length);
    }

    private static async Task<(int Status, JsonElement Body)> InvokeThrowing(Exception exception)
    {
        var context = NewContext();
        await NewMiddleware(_ => throw exception).InvokeAsync(context);

        context.Response.Body.Position = 0;
        using var doc = await JsonDocument.ParseAsync(context.Response.Body);
        return (context.Response.StatusCode, doc.RootElement.Clone());
    }

    private static DefaultHttpContext NewContext() => new() { Response = { Body = new MemoryStream() } };

    private static ExceptionHandlingMiddleware NewMiddleware(RequestDelegate next)
    {
        // Mirror Program.cs: camelCase (web defaults) and string enums.
        var options = new JsonOptions();
        options.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
        return new ExceptionHandlingMiddleware(next, NullLogger<ExceptionHandlingMiddleware>.Instance, Options.Create(options));
    }
}
