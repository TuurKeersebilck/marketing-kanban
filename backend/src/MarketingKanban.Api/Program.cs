using System.Text.Json.Serialization;
using MarketingKanban.Api.Configuration;
using MarketingKanban.Api.Contracts;
using MarketingKanban.Api.Middleware;
using MarketingKanban.Api.Services;
using MarketingKanban.Application;
using MarketingKanban.Application.Abstractions;
using MarketingKanban.Infrastructure;
using MarketingKanban.Infrastructure.Persistence;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Serilog;

Log.Logger = new LoggerConfiguration()
    .WriteTo.Console()
    .CreateBootstrapLogger();

try
{
    DotEnv.Load(Path.Combine(Directory.GetCurrentDirectory(), ".env"));

    var builder = WebApplication.CreateBuilder(args);

    builder.Host.UseSerilog((ctx, lc) => lc
        .ReadFrom.Configuration(ctx.Configuration)
        .WriteTo.Console(outputTemplate: "[{Timestamp:HH:mm:ss} {Level:u3}] {Message:lj}{NewLine}{Exception}"));

    var connectionString = Environment.GetEnvironmentVariable("CONNECTION_STRING")
        ?? builder.Configuration.GetConnectionString("Default")
        ?? throw new InvalidOperationException("CONNECTION_STRING must be set (see .env.template).");

    builder.Services
        .AddControllers()
        .AddJsonOptions(o => o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
    // Same settings for everything written outside MVC (middleware, minimal endpoints).
    builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));

    // Model-binding failures use the same ErrorResponse shape as domain validation errors.
    builder.Services.Configure<ApiBehaviorOptions>(o => o.InvalidModelStateResponseFactory = ctx =>
    {
        var errors = ctx.ModelState
            .Where(e => e.Value?.Errors.Count > 0)
            .ToDictionary(
                e => e.Key,
                e => e.Value!.Errors.Select(x => string.IsNullOrEmpty(x.ErrorMessage) ? "Invalid value." : x.ErrorMessage).ToArray());
        return new BadRequestObjectResult(new ErrorResponse("VALIDATION_FAILED", "One or more fields are invalid.", errors));
    });

    builder.Services.AddOpenApi();
    builder.Services.AddHttpContextAccessor();
    builder.Services.AddScoped<ICurrentUser, HttpCurrentUser>();

    builder.Services
        .AddApplication()
        .AddInfrastructure(connectionString);

    var app = builder.Build();

    if (app.Configuration.GetValue("MIGRATE_ON_STARTUP", true))
    {
        using var scope = app.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.Migrate();
    }

    app.UseMiddleware<ExceptionHandlingMiddleware>();
    app.UseSerilogRequestLogging();

    if (app.Environment.IsDevelopment())
        app.MapOpenApi();

    // Public: used by the Docker healthcheck. Reports only Healthy/Unhealthy, never details.
    app.MapHealthChecks("/api/health", new HealthCheckOptions
    {
        ResponseWriter = (ctx, report) => ctx.Response.WriteAsJsonAsync(new { status = report.Status.ToString() }),
    }).AllowAnonymous();

    app.MapControllers();

    // Unknown API routes get the standard error shape instead of an empty 404.
    app.MapFallback("/api/{**path}", (HttpContext ctx) =>
        Results.Json(new ErrorResponse("NOT_FOUND", "This endpoint does not exist."), statusCode: StatusCodes.Status404NotFound))
        .AllowAnonymous();

    app.Run();
}
catch (Exception ex) when (ex is not HostAbortedException)
{
    Log.Fatal(ex, "Application terminated unexpectedly");
    throw;
}
finally
{
    Log.CloseAndFlush();
}

/// <summary>Exposed for WebApplicationFactory in the test project.</summary>
public partial class Program;
