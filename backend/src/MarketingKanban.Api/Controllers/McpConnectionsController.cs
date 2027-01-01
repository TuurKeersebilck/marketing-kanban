using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using MarketingKanban.Api.Authorization;
using MarketingKanban.Api.Mcp;
using MarketingKanban.Application.Abstractions;
using MarketingKanban.Application.Mcp;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Exceptions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.WebUtilities;

namespace MarketingKanban.Api.Controllers;

public sealed record RegisterClientRequest(
    [property: JsonPropertyName("client_name")] string? ClientName,
    [property: JsonPropertyName("redirect_uris")] IReadOnlyList<string>? RedirectUris);

/// <summary>What an assistant sends the browser to <c>/connect</c> with, passed on by that page.</summary>
public record AuthorizationRequest(
    string? ResponseType, string? ClientId, string? RedirectUri, string? CodeChallenge, string? CodeChallengeMethod,
    [MaxLength(2000)] string? State, string? Resource);

public sealed record AuthorizationDecision(
    string? ResponseType, string? ClientId, string? RedirectUri, string? CodeChallenge, string? CodeChallengeMethod,
    [MaxLength(2000)] string? State, string? Resource, [Required] bool? Approve, bool CanWrite)
    : AuthorizationRequest(ResponseType, ClientId, RedirectUri, CodeChallenge, CodeChallengeMethod, State, Resource);

public sealed record ConsentDto(string ClientName, string RedirectHost, bool IsThisComputer);

public sealed record RedirectDto(string RedirectTo);

/// <summary>
/// Connecting AI assistants (#156): the smallest OAuth 2.1 server the MCP spec allows. Public clients with PKCE
/// (S256 only), one resource, no scopes: the user picks reading or also changing on the consent page.
/// </summary>
public sealed class McpConnectionsController(
    McpConnectionService connections, McpClients clients, AppLinks links, ILogger<McpConnectionsController> logger) : ApiControllerBase
{
    private string Issuer => links.Absolute("").TrimEnd('/');

    /// <summary>Public by nature: only says where to sign in.</summary>
    [HttpGet(McpPaths.ResourceMetadata)]
    [AllowAnonymous]
    public object ResourceMetadata() => new
    {
        resource = connections.Url,
        authorization_servers = new[] { Issuer },
        bearer_methods_supported = new[] { "header" },
    };

    [HttpGet(McpPaths.ServerMetadata)]
    [AllowAnonymous]
    public object ServerMetadata() => new
    {
        issuer = Issuer,
        authorization_endpoint = links.Absolute("/connect"),
        token_endpoint = links.Absolute(McpPaths.Token),
        registration_endpoint = links.Absolute(McpPaths.Register),
        response_types_supported = new[] { "code" },
        grant_types_supported = new[] { "authorization_code", "refresh_token" },
        code_challenge_methods_supported = new[] { "S256" },
        token_endpoint_auth_methods_supported = new[] { "none" },
        authorization_response_iss_parameter_supported = true,
    };

    /// <summary>An assistant introduces itself. Gives nothing away and stores nothing (see <see cref="McpClients"/>).</summary>
    [HttpPost(McpPaths.Register)]
    [AllowAnonymous]
    [EnableRateLimiting(LoginRateLimit.McpSignInPolicy)]
    [RequestSizeLimit(16 * 1024)]
    public IActionResult Register(RegisterClientRequest request)
    {
        if (clients.Register(request.ClientName, request.RedirectUris) is not { } clientId)
        {
            logger.LogWarning("MCP: registration refused, redirect addresses must be https or on the user's own computer: {RedirectUris}",
                string.Join(", ", (request.RedirectUris ?? []).Take(McpClients.MaxRedirectUris).Select(u => u is null ? "null" : u[..Math.Min(u.Length, 100)])));
            return OAuthError("invalid_redirect_uri", "Redirect addresses must be https, or http on localhost.");
        }
        var client = clients.Read(clientId)!;
        logger.LogInformation("MCP: {Client} registered", client.Name);
        Response.Headers.CacheControl = "no-store";
        return StatusCode(StatusCodes.Status201Created, new
        {
            client_id = clientId,
            client_name = client.Name,
            redirect_uris = client.RedirectUris,
            grant_types = new[] { "authorization_code", "refresh_token" },
            response_types = new[] { "code" },
            token_endpoint_auth_method = "none",
        });
    }

    /// <summary>For the consent page: who is asking. Refuses a bad request here, so nothing is ever sent to a wrong address.</summary>
    [HttpGet("api/oauth/authorize")]
    [Authorize]
    public ConsentDto Consent([FromQuery] AuthorizationRequest request)
    {
        var client = Validate(request);
        var target = new Uri(request.RedirectUri!);
        return new ConsentDto(client.Name, McpClients.HostOf(request.RedirectUri!), McpClients.IsLoopback(target));
    }

    /// <summary>The user's answer, sent by the app with its cookie and CSRF header. Returns where the browser goes next.</summary>
    [HttpPost("api/oauth/authorize")]
    [Authorize]
    public async Task<RedirectDto> Decide(AuthorizationDecision request, CancellationToken ct)
    {
        var client = Validate(request);
        var answer = new Dictionary<string, string?> { ["iss"] = Issuer };
        if (request.State is not null)
            answer["state"] = request.State;
        if (request.Approve!.Value)
            answer["code"] = await connections.ApproveAsync(request.ClientId!, client.Name, request.RedirectUri!, request.CodeChallenge!, request.CanWrite, AuthCookie.SessionId(User), ct);
        else
        {
            answer["error"] = "access_denied";
            logger.LogInformation("MCP: user {UserId} declined {Client}", CurrentUserId, client.Name);
        }
        return new RedirectDto(QueryHelpers.AddQueryString(request.RedirectUri!, answer));
    }

    [HttpPost(McpPaths.Token)]
    [AllowAnonymous]
    [EnableRateLimiting(LoginRateLimit.McpSignInPolicy)]
    [Consumes("application/x-www-form-urlencoded")]
    [RequestSizeLimit(16 * 1024)]
    public async Task<IActionResult> Token(CancellationToken ct)
    {
        var form = await Request.ReadFormAsync(ct);
        string? Field(string name) => form[name] is { Count: 1 } v && !string.IsNullOrEmpty(v) ? v.ToString() : null;

        if (Field("client_id") is not { } clientId || clients.Read(clientId) is null)
        {
            logger.LogWarning("MCP: token request refused, unknown client");
            return OAuthError("invalid_client", "Unknown client. Register again.", StatusCodes.Status401Unauthorized);
        }
        if (Field("resource") is { } resource && !IsOurs(resource))
            return OAuthError("invalid_target", "Tokens are only given for this app.");

        McpTokens? tokens;
        switch (Field("grant_type"))
        {
            case "authorization_code":
                if (Field("code") is not { } code || Field("redirect_uri") is not { } redirectUri || Field("code_verifier") is not { } verifier)
                    return OAuthError("invalid_request", "code, redirect_uri and code_verifier are required.");
                tokens = await connections.ExchangeCodeAsync(clientId, code, redirectUri, verifier, ct);
                break;
            case "refresh_token":
                if (Field("refresh_token") is not { } refreshToken)
                    return OAuthError("invalid_request", "refresh_token is required.");
                tokens = await connections.RefreshAsync(clientId, refreshToken, ct);
                break;
            default:
                return OAuthError("unsupported_grant_type", "Use authorization_code or refresh_token.");
        }
        if (tokens is null)
            return OAuthError("invalid_grant", "This sign-in is no longer valid. Connect again.");
        Response.Headers.CacheControl = "no-store";
        return Ok(new { access_token = tokens.AccessToken, token_type = "Bearer", expires_in = tokens.ExpiresInSeconds, refresh_token = tokens.RefreshToken });
    }

    /// <summary>The caller's own connections, for Settings → Your account → AI assistants.</summary>
    [HttpGet("api/me/mcp")]
    [Authorize]
    public Task<McpOverviewDto> Mine(CancellationToken ct) => connections.MineAsync(ct);

    [HttpDelete("api/me/mcp/{id:guid}")]
    [Authorize]
    public async Task<IActionResult> Disconnect(Guid id, CancellationToken ct)
    {
        await connections.DisconnectAsync(id, ct);
        return NoContent();
    }

    /// <summary>Everyone's connections, for Workspace Admins. The service checks the permission.</summary>
    [HttpGet("api/settings/mcp/connections")]
    [RequiresPermission(Permission.WorkspaceManageUsers)]
    public Task<IReadOnlyList<McpWorkspaceConnectionDto>> All(CancellationToken ct) => connections.AllAsync(ct);

    [HttpDelete("api/settings/mcp/connections/{id:guid}")]
    [RequiresPermission(Permission.WorkspaceManageUsers)]
    public async Task<IActionResult> DisconnectAny(Guid id, CancellationToken ct)
    {
        await connections.DisconnectAnyAsync(id, ct);
        return NoContent();
    }

    private McpClient Validate(AuthorizationRequest r)
    {
        var client = clients.Read(r.ClientId);
        var problem = client is null ? "unknown client"
            : !McpClients.Matches(client, r.RedirectUri) ? "redirect address not registered"
            : r.ResponseType != "code" ? "response_type isn't code"
            : r.CodeChallengeMethod != "S256" || r.CodeChallenge is not { Length: 43 } ? "no S256 code challenge"
            : r.Resource is not null && !IsOurs(r.Resource) ? "meant for another address"
            : null;
        if (problem is null)
            return client!;
        logger.LogWarning("MCP: connect request refused, {Reason}", problem);
        throw new Domain.Exceptions.ValidationException("CONNECT_REQUEST_INVALID", $"This connect request isn't valid ({problem}). Start again from your AI assistant.");
    }

    private bool IsOurs(string resource) => string.Equals(resource.TrimEnd('/'), connections.Url, StringComparison.OrdinalIgnoreCase);

    private ObjectResult OAuthError(string error, string description, int status = StatusCodes.Status400BadRequest)
    {
        Response.Headers.CacheControl = "no-store";
        return StatusCode(status, new { error, error_description = description });
    }
}
