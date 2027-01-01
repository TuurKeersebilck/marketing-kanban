using System.Text.Json.Serialization;
using MarketingKanban.Api.Authorization;
using MarketingKanban.Api.Configuration;
using MarketingKanban.Api.Contracts;
using MarketingKanban.Api.Mcp;
using MarketingKanban.Api.Middleware;
using MarketingKanban.Api.Services;
using MarketingKanban.Application;
using MarketingKanban.Application.Auth;
using MarketingKanban.Application.Abstractions;
using MarketingKanban.Infrastructure;
using MarketingKanban.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Serilog;

// A plain (not reloadable) startup logger: UseSerilog below replaces it with the configured one.
// CreateBootstrapLogger can only be frozen once per process, which breaks running several app
// hosts in one process (the integration tests do exactly that).
Log.Logger = new LoggerConfiguration()
    .WriteTo.Console()
    .CreateLogger();

try
{
    DotEnv.Load(Path.Combine(Directory.GetCurrentDirectory(), ".env"));

    var builder = WebApplication.CreateBuilder(args);

    builder.Host.UseSerilog((ctx, lc) => lc
        .ReadFrom.Configuration(ctx.Configuration)
        .Enrich.With<OneLineLogValues>()
        .Enrich.With<HideFeedAddresses>()
        .WriteTo.Console(outputTemplate: "[{Timestamp:HH:mm:ss} {Level:u3}] {Message:lj}{NewLine}{Exception}"));

    // Read through configuration, not Environment: environment variables (and .env) are part of it,
    // and test hosts can override it, so a test never touches the machine's real database.
    var connectionString = builder.Configuration["CONNECTION_STRING"]
        ?? throw new InvalidOperationException("CONNECTION_STRING must be set (see .env.template).");

    builder.Services
        .AddControllers(o => o.Filters.Add<PermissionDeclarationFilter>())
        .AddJsonOptions(o => o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
    // Live board updates (#35): enums as names, like the REST API.
    builder.Services.AddSignalR().AddJsonProtocol(o => o.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
    builder.Services.AddSingleton<MarketingKanban.Api.Realtime.BoardConnections>();
    builder.Services.AddSingleton<MarketingKanban.Api.Realtime.LiveSessions>();
    builder.Services.AddHostedService<MarketingKanban.Api.Realtime.LiveSessionSweepWorker>();
    builder.Services.AddSingleton<MarketingKanban.Application.Realtime.IBoardEvents, MarketingKanban.Api.Realtime.BoardEvents>();
    builder.Services.AddSingleton<MarketingKanban.Application.Realtime.IInboxEvents, MarketingKanban.Api.Realtime.InboxEvents>();

    // Same settings for everything written outside MVC (middleware, minimal endpoints).
    builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));

    // Model-binding failures use the same ErrorResponse shape as domain validation errors.
    builder.Services.Configure<ApiBehaviorOptions>(o => o.InvalidModelStateResponseFactory = ctx =>
        new BadRequestObjectResult(ModelStateErrors.ToErrorResponse(ctx.ModelState)));

    // Client IP and scheme come from X-Forwarded-* set by the proxies in front of the API (the per-IP
    // limits depend on it), see ProxyHops. The API container publishes no port, so only those proxies
    // reach it, which is why any proxy address is accepted.
    var trustedProxyHops = ProxyHops.From(builder.Configuration["TRUSTED_PROXY_HOPS"]);
    builder.Services.Configure<ForwardedHeadersOptions>(o =>
    {
        o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        o.ForwardLimit = trustedProxyHops;
        o.KnownIPNetworks.Clear();
        o.KnownProxies.Clear();
    });

    builder.Services.AddOpenApi();
    // Links in emails. Required outside Development (checked here, so a missing value stops the
    // start instead of failing the first invite); locally the Vite dev server.
    var appUrl = builder.Configuration["APP_URL"];
    var appLinks = new AppLinks(string.IsNullOrWhiteSpace(appUrl) && builder.Environment.IsDevelopment() ? "http://localhost:5173" : appUrl);
    if (!appLinks.IsConfigured)
        throw new InvalidOperationException("APP_URL must be the app's absolute http(s) address, e.g. https://kanban.example.com.");
    builder.Services.AddSingleton(appLinks);

    // Sign-in is an encrypted, HttpOnly cookie holding the user id and a session id. Every request
    // checks the session row (AuthCookie.ValidateAsync), so logout and disabling a user take effect
    // at once. Permissions are checked in services through IAccessService, not with policies.
    var authentication = builder.Services
        .AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
        .AddCookie(AuthCookie.Configure);
    // Passwords, and Google too when its client id and secret are set (#200, #214).
    var signIn = SignInSettings.From(builder.Configuration["GOOGLE_CLIENT_ID"], builder.Configuration["GOOGLE_CLIENT_SECRET"]);
    builder.Services.AddSingleton(signIn);
    if (signIn.HasGoogle)
        authentication.AddGoogleSignIn(signIn, appLinks);
    builder.Services.AddAuthorization();
    builder.Services.AddMcp(); // AI assistants (#156), switched on in Settings
    builder.Services.AddRateLimiter(LoginRateLimit.Configure);

    builder.Services.AddHttpContextAccessor();
    builder.Services.AddScoped<ICurrentUser, HttpCurrentUser>();

    builder.Services
        .AddApplication()
        .AddInfrastructure(connectionString, builder.Configuration);

    var app = builder.Build();

    if (app.Configuration.GetValue("MIGRATE_ON_STARTUP", true))
    {
        using var scope = app.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<AppDbContext>().Database;
        // Not the 30 seconds of a request: filling a new column or index can take longer with a lot of data, and giving up
        // would undo it and fail the same way at every start.
        database.SetCommandTimeout(TimeSpan.FromHours(1));
        database.Migrate();
    }

    if (app.Configuration.GetValue("BOOTSTRAP_ADMIN", true))
    {
        // A bad ADMIN_* value is logged, not fatal: a crash loop would take the whole app down.
        try
        {
            using var scope = app.Services.CreateScope();
            await scope.ServiceProvider.GetRequiredService<AdminBootstrapper>().RunAsync(
                app.Configuration["ADMIN_EMAIL"], app.Configuration["ADMIN_PASSWORD"], app.Configuration["ADMIN_NAME"],
                CancellationToken.None);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Could not set up the first Workspace Admin; fix the ADMIN_* variables and restart");
        }
    }

    app.UseForwardedHeaders();

    // Request logging sits outside the exception middleware so it logs the final status code;
    // inside it, every domain error would also be logged as an Error with status 500.
    app.UseSerilogRequestLogging();
    app.UseMiddleware<ExceptionHandlingMiddleware>();

    // Empty 4xx responses under /api (unknown route, wrong method, and later 401/403 from auth)
    // get the standard error shape.
    app.UseStatusCodePages(ctx => ApiStatusCodeResponses.WriteAsync(ctx.HttpContext));
    app.UseMiddleware<RequireAjaxHeaderMiddleware>();
    app.UseMiddleware<HubOriginMiddleware>();
    app.UseMiddleware<McpSwitchMiddleware>();

    if (signIn.HasGoogle)
        app.UseMiddleware<GoogleCallbackLimitMiddleware>();
    app.UseAuthentication();
    app.UseAuthorization();
    app.UseRateLimiter();
    app.UseMiddleware<MarketingKanban.Api.Realtime.InboxSignalMiddleware>();

    if (app.Environment.IsDevelopment())
        app.MapOpenApi();

    // Public: used by the Docker healthcheck. Reports only Healthy/Unhealthy, never details.
    app.MapHealthChecks("/api/health", new HealthCheckOptions
    {
        ResponseWriter = (ctx, report) => ctx.Response.WriteAsJsonAsync(new { status = report.Status.ToString() }),
    }).AllowAnonymous();

    app.MapControllers();
    app.MapMcpServer();
    app.MapHub<MarketingKanban.Api.Realtime.BoardHub>(MarketingKanban.Api.Realtime.BoardHub.Path);

    await app.RunAsync();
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
