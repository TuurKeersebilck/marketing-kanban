using System.Security.Claims;
using System.Text.Encodings.Web;
using MarketingKanban.Api.Contracts;
using MarketingKanban.Application.Abstractions;
using MarketingKanban.Application.Mcp;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace MarketingKanban.Api.Mcp;

/// <summary>
/// Signs in a request to <c>/api/mcp</c> by its bearer token (#156). Only that endpoint uses this scheme and it
/// uses no other, so the session cookie doesn't work there and a token works nowhere else.
/// </summary>
public sealed class McpTokenHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder,
    McpConnectionService connections, AppLinks links)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "Mcp";
    public const string ConnectionClaim = "mcp-connection";
    public const string WriteClaim = "mcp-write";

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var header = Request.Headers.Authorization.ToString();
        if (!header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            return AuthenticateResult.NoResult();
        if (await connections.AuthenticateAsync(header["Bearer ".Length..].Trim(), Context.RequestAborted) is not { } caller)
            return AuthenticateResult.Fail("Invalid or expired token.");

        var identity = new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, caller.UserId.ToString()), new Claim(ConnectionClaim, caller.ConnectionId.ToString())], SchemeName);
        if (caller.CanWrite)
            identity.AddClaim(new Claim(WriteClaim, "true"));
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName));
    }

    /// <summary>Tells the assistant where to sign in: this is what starts the connect flow.</summary>
    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = StatusCodes.Status401Unauthorized;
        var error = Request.Headers.Authorization.Count > 0 ? "error=\"invalid_token\", " : "";
        Response.Headers.WWWAuthenticate = $"Bearer {error}resource_metadata=\"{links.Absolute(McpPaths.ResourceMetadata)}\"";
        return Task.CompletedTask;
    }
}

public static class McpPaths
{
    public const string ResourceMetadata = "/.well-known/oauth-protected-resource" + McpConnectionService.EndpointPath;
    public const string ServerMetadata = "/.well-known/oauth-authorization-server";
    public const string Register = "/api/oauth/register";
    public const string Token = "/api/oauth/token";

    /// <summary>
    /// Called by assistants, which don't send X-Requested-With. Safe without that CSRF check only because none
    /// of these look at the session cookie: registering and tokens are anonymous, /api/mcp takes only a token.
    /// </summary>
    public static bool IsCalledByAssistants(PathString path) =>
        path.Equals(McpConnectionService.EndpointPath) || path.Equals(McpConnectionService.EndpointPath + "/") || path.Equals(Register) || path.Equals(Token);
}

/// <summary>
/// With AI assistants switched off in Settings, everything about them answers 404, before any token is looked
/// at. Also refuses browsers on other sites (the MCP spec asks for an Origin check on the endpoint).
/// </summary>
public sealed class McpSwitchMiddleware(RequestDelegate next, AppLinks links, ILogger<McpSwitchMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context, McpConnectionService connections)
    {
        var path = context.Request.Path;
        var endpoint = path.StartsWithSegments(McpConnectionService.EndpointPath);
        if (!endpoint && !path.StartsWithSegments("/api/oauth") && path.Value?.StartsWith("/.well-known/oauth-", StringComparison.OrdinalIgnoreCase) != true)
        {
            await next(context);
            return;
        }
        if (!await connections.IsEnabledAsync(context.RequestAborted))
        {
            logger.LogInformation("MCP: {Path} refused, AI assistants are switched off in Settings", path.Value);
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            await context.Response.WriteAsJsonAsync(new ErrorResponse("MCP_DISABLED",
                "AI assistants are switched off. A workspace admin can turn them on in Settings."));
            return;
        }
        if (endpoint && context.Request.Headers.Origin is { Count: > 0 } origin
            && !string.Equals(origin.ToString(), links.Origin, StringComparison.OrdinalIgnoreCase))
        {
            logger.LogWarning("MCP: refused a browser request from {Origin}", origin.ToString());
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            await context.Response.WriteAsJsonAsync(new ErrorResponse("ORIGIN_NOT_ALLOWED", "Requests from another website are refused."));
            return;
        }
        await next(context);
    }
}
