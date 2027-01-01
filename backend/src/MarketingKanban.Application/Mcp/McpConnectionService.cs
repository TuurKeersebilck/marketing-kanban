using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using MarketingKanban.Application.Abstractions;
using MarketingKanban.Application.Auth;
using MarketingKanban.Application.Authorization;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;
using MarketingKanban.Domain.Exceptions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace MarketingKanban.Application.Mcp;

public sealed record McpCallDto(DateTimeOffset At, string Tool, string? Target, string? Error);

/// <param name="Calls">The latest changes and errors, newest first.</param>
public sealed record McpConnectionDto(
    Guid Id, string ClientName, string RedirectHost, bool CanWrite, DateTimeOffset CreatedAt, DateTimeOffset? LastUsedAt,
    IReadOnlyList<McpCallDto> Calls);

/// <summary>For Settings → Your account → AI assistants. <paramref name="Url"/> is what people paste into their assistant.</summary>
public sealed record McpOverviewDto(bool Enabled, string Url, IReadOnlyList<McpConnectionDto> Connections);

/// <summary>For Workspace → AI assistants: whose assistant it is, without what it did (that stays the person's own).</summary>
public sealed record McpWorkspaceConnectionDto(
    Guid Id, Guid UserId, string UserName, string? UserEmail, string ClientName, string RedirectHost, bool CanWrite,
    DateTimeOffset CreatedAt, DateTimeOffset? LastUsedAt);

public sealed record McpTokens(string AccessToken, int ExpiresInSeconds, string RefreshToken, bool CanWrite);

/// <summary>Whose token a request carries and what it may do.</summary>
public sealed record McpCaller(Guid UserId, Guid ConnectionId, bool CanWrite);

/// <summary>
/// Connections of AI assistants (#156, security#AI assistants): approve, exchange, refresh, check, end. Every
/// refusal is logged with its reason and never with a code or token. Callers get only "invalid grant".
/// </summary>
public sealed class McpConnectionService(
    IAppDbContext db, ICurrentUser currentUser, IAccessService access, TimeProvider time, AppLinks links, ILogger<McpConnectionService> logger)
{
    public const string EndpointPath = "/api/mcp";
    public static readonly TimeSpan CodeLifetime = TimeSpan.FromMinutes(1);
    public static readonly TimeSpan AccessLifetime = TimeSpan.FromHours(1);
    /// <summary>From the last refresh: an assistant nobody uses for this long has to be connected again.</summary>
    public static readonly TimeSpan RefreshLifetime = TimeSpan.FromDays(60);
    /// <summary>Two refreshes at the same moment are a client being busy, not a stolen token.</summary>
    public static readonly TimeSpan ReuseGrace = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan CallRetention = TimeSpan.FromDays(30);
    public const int CallsShown = 20;

    public Task<bool> IsEnabledAsync(CancellationToken ct) =>
        db.Workspaces.Where(w => w.Id == Workspace.SingletonId).Select(w => w.McpEnabled).SingleAsync(ct);

    public string Url => links.Absolute(EndpointPath);

    /// <summary>The signed-in user approved a client: returns the one-time code it exchanges for tokens.</summary>
    public async Task<string> ApproveAsync(string clientId, string clientName, string redirectUri, string codeChallenge, bool canWrite, Guid? sessionId, CancellationToken ct)
    {
        var userId = Me();
        var now = time.GetUtcNow();
        var code = SecureTokens.Create();
        var connection = new McpConnection
        {
            Id = Guid.NewGuid(), UserId = userId, ClientName = clientName, RedirectHost = new Uri(redirectUri).Host, CanWrite = canWrite,
            CreatedAt = now, ClientIdHash = SecureTokens.Hash(clientId), CodeHash = SecureTokens.Hash(code), CodeChallenge = codeChallenge,
            RedirectUri = redirectUri, CodeExpiresAt = now + CodeLifetime,
        };
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.HoldSessionAsync(userId, sessionId, ct); // or a copied session could leave an assistant that outlives it
        db.McpConnections.Add(connection);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        logger.LogInformation("MCP: user {UserId} approved {Client} ({Host}), connection {ConnectionId}, changes allowed: {CanWrite}",
            userId, connection.ClientName, connection.RedirectHost, connection.Id, canWrite);
        return code;
    }

    /// <summary>Null when the code can't be used: unknown, used, expired, of another client, or without the right PKCE verifier.</summary>
    public async Task<McpTokens?> ExchangeCodeAsync(string clientId, string code, string redirectUri, string verifier, CancellationToken ct)
    {
        var hash = SecureTokens.Hash(code);
        var now = time.GetUtcNow();
        var found = await db.McpConnections.AsNoTracking().SingleOrDefaultAsync(c => c.CodeHash == hash, ct);
        var refusal = found is null ? "unknown or already used code"
            : found.CodeExpiresAt <= now ? "expired code"
            : found.ClientIdHash != SecureTokens.Hash(clientId) ? "code of another client"
            : found.RedirectUri != redirectUri ? "different redirect_uri"
            : found.CodeChallenge != Challenge(verifier) ? "wrong PKCE verifier"
            : null;
        if (refusal is not null)
        {
            logger.LogWarning("MCP: code refused, {Reason} (connection {ConnectionId})", refusal, found?.Id);
            return null;
        }
        // The hash in the WHERE is the claim: of two requests with one code, exactly one gets tokens.
        return await IssueAsync(db.McpConnections.Where(c => c.CodeHash == hash), found!, null, now, ct);
    }

    /// <summary>
    /// New tokens for a refresh token, which then stops working. One that was already replaced ends the whole
    /// connection: either the client or a thief holds a copy, and the owner can simply connect again.
    /// </summary>
    public async Task<McpTokens?> RefreshAsync(string clientId, string refreshToken, CancellationToken ct)
    {
        var hash = SecureTokens.Hash(refreshToken);
        var now = time.GetUtcNow();
        var found = await db.McpConnections.AsNoTracking().SingleOrDefaultAsync(c => c.RefreshTokenHash == hash, ct);
        if (found is null)
        {
            var replaced = await db.McpConnections.AsNoTracking().FirstOrDefaultAsync(c => c.PreviousRefreshTokenHash == hash, ct);
            if (replaced is not null && now - replaced.RefreshedAt > ReuseGrace)
            {
                await db.McpConnections.Where(c => c.Id == replaced.Id).ExecuteDeleteAsync(ct);
                logger.LogWarning("MCP: a replaced refresh token was used again, connection {ConnectionId} of user {UserId} ended", replaced.Id, replaced.UserId);
            }
            else
                logger.LogWarning("MCP: refresh refused, unknown or just replaced token (connection {ConnectionId})", replaced?.Id);
            return null;
        }
        if (found.RefreshExpiresAt <= now || found.ClientIdHash != SecureTokens.Hash(clientId))
        {
            logger.LogWarning("MCP: refresh refused, {Reason} (connection {ConnectionId})",
                found.RefreshExpiresAt <= now ? "expired" : "token of another client", found.Id);
            return null;
        }
        return await IssueAsync(db.McpConnections.Where(c => c.RefreshTokenHash == hash), found, hash, now, ct);
    }

    private async Task<McpTokens?> IssueAsync(IQueryable<McpConnection> claim, McpConnection connection, string? previous, DateTimeOffset now, CancellationToken ct)
    {
        var access = SecureTokens.Create();
        var refresh = SecureTokens.Create();
        string accessHash = SecureTokens.Hash(access), refreshHash = SecureTokens.Hash(refresh);
        var claimed = await claim.Where(c => !c.User.IsDisabled).ExecuteUpdateAsync(s => s
            .SetProperty(c => c.CodeHash, (string?)null).SetProperty(c => c.CodeChallenge, (string?)null)
            .SetProperty(c => c.RedirectUri, (string?)null).SetProperty(c => c.CodeExpiresAt, (DateTimeOffset?)null)
            .SetProperty(c => c.AccessTokenHash, accessHash).SetProperty(c => c.AccessExpiresAt, now + AccessLifetime)
            .SetProperty(c => c.RefreshTokenHash, refreshHash).SetProperty(c => c.RefreshExpiresAt, now + RefreshLifetime)
            .SetProperty(c => c.PreviousRefreshTokenHash, previous).SetProperty(c => c.RefreshedAt, now), ct);
        if (claimed != 1)
        {
            logger.LogWarning("MCP: no tokens given, another request was first or the user is disabled (connection {ConnectionId})", connection.Id);
            return null;
        }
        logger.LogInformation("MCP: tokens {How} for connection {ConnectionId}", previous is null ? "issued" : "refreshed", connection.Id);
        return new McpTokens(access, (int)AccessLifetime.TotalSeconds, refresh, connection.CanWrite);
    }

    /// <summary>Who a request's token belongs to; null when it isn't valid (any more). Read from the database every time.</summary>
    public async Task<McpCaller?> AuthenticateAsync(string accessToken, CancellationToken ct)
    {
        var hash = SecureTokens.Hash(accessToken);
        var now = time.GetUtcNow();
        var found = await db.McpConnections.Where(c => c.AccessTokenHash == hash)
            .Select(c => new { c.Id, c.UserId, c.CanWrite, c.AccessExpiresAt, c.LastUsedAt, c.User.IsDisabled }).SingleOrDefaultAsync(ct);
        if (found is null || found.IsDisabled)
        {
            logger.LogWarning("MCP: request refused, {Reason}", found is null ? "unknown token (connection ended?)" : "the user is disabled");
            return null;
        }
        if (found.AccessExpiresAt <= now)
        {
            // Every hour, and normally followed by a refresh: not worth a warning.
            logger.LogInformation("MCP: access token expired for connection {ConnectionId}", found.Id);
            return null;
        }
        if (found.LastUsedAt is null || now - found.LastUsedAt > TimeSpan.FromMinutes(1))
            await db.McpConnections.Where(c => c.Id == found.Id).ExecuteUpdateAsync(s => s.SetProperty(c => c.LastUsedAt, now), ct);
        return new McpCaller(found.UserId, found.Id, found.CanWrite);
    }

    public async Task<McpOverviewDto> MineAsync(CancellationToken ct)
    {
        var userId = Me();
        var now = time.GetUtcNow();
        var connections = await db.McpConnections.AsNoTracking()
            .Where(c => c.UserId == userId && c.RefreshTokenHash != null && c.RefreshExpiresAt > now)
            .OrderByDescending(c => c.CreatedAt)
            .Select(c => new McpConnectionDto(c.Id, c.ClientName, c.RedirectHost, c.CanWrite, c.CreatedAt, c.LastUsedAt,
                db.McpCalls.Where(l => l.ConnectionId == c.Id).OrderByDescending(l => l.At).Take(CallsShown)
                    .Select(l => new McpCallDto(l.At, l.Tool, l.Target, l.Error)).ToList()))
            .ToListAsync(ct);
        return new McpOverviewDto(await IsEnabledAsync(ct), Url, connections);
    }

    public async Task DisconnectAsync(Guid connectionId, CancellationToken ct)
    {
        var userId = Me();
        if (await db.McpConnections.Where(c => c.Id == connectionId && c.UserId == userId).ExecuteDeleteAsync(ct) == 0)
            throw new NotFoundException("CONNECTION_NOT_FOUND", "This connection no longer exists.");
        logger.LogInformation("MCP: user {UserId} ended connection {ConnectionId}", userId, connectionId);
    }

    /// <summary>Every working connection in the workspace, for Workspace Admins (#164). Newest first.</summary>
    public async Task<IReadOnlyList<McpWorkspaceConnectionDto>> AllAsync(CancellationToken ct)
    {
        await access.RequireAsync(Permission.WorkspaceManageUsers, ct);
        var now = time.GetUtcNow();
        return await db.McpConnections.AsNoTracking()
            .Where(c => c.RefreshTokenHash != null && c.RefreshExpiresAt > now)
            .OrderByDescending(c => c.CreatedAt)
            .Select(c => new McpWorkspaceConnectionDto(c.Id, c.UserId, c.User.DisplayName, c.User.Email, c.ClientName, c.RedirectHost,
                c.CanWrite, c.CreatedAt, c.LastUsedAt))
            .ToListAsync(ct);
    }

    /// <summary>A Workspace Admin ends someone's connection, for instance one they don't recognise (#164).</summary>
    public async Task DisconnectAnyAsync(Guid connectionId, CancellationToken ct)
    {
        await access.RequireAsync(Permission.WorkspaceManageUsers, ct);
        if (await db.McpConnections.Where(c => c.Id == connectionId).ExecuteDeleteAsync(ct) == 0)
            throw new NotFoundException("CONNECTION_NOT_FOUND", "This connection no longer exists.");
        logger.LogInformation("MCP: admin {UserId} ended connection {ConnectionId}", Me(), connectionId);
    }

    /// <summary>Removes call records past <see cref="CallRetention"/> and connections nobody can use any more. Returns how many.</summary>
    public async Task<int> CleanupAsync(CancellationToken ct)
    {
        var now = time.GetUtcNow();
        return await db.McpCalls.Where(c => c.At < now - CallRetention).ExecuteDeleteAsync(ct)
            + await db.McpConnections.Where(c => c.RefreshExpiresAt < now || (c.RefreshTokenHash == null && c.CodeExpiresAt < now)).ExecuteDeleteAsync(ct);
    }

    /// <summary>For the owner's list under Account.</summary>
    public async Task RecordCallAsync(Guid connectionId, string tool, string? target, string? error, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        db.McpCalls.Add(new McpCall
        {
            Id = Guid.NewGuid(), ConnectionId = connectionId, At = now, Tool = Cut(tool, 50)!, Target = Cut(target, 100), Error = Cut(error, 300),
        });
        await db.SaveChangesAsync(ct);
    }

    private static string? Cut(string? s, int max) => s is null || s.Length <= max ? s : s[..max];

    private static string Challenge(string verifier) => Base64Url.EncodeToString(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));

    private Guid Me() => currentUser.UserId ?? throw new UnauthorizedException("UNAUTHORIZED", "You need to sign in.");
}
