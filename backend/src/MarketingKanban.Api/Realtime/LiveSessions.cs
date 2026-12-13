using MarketingKanban.Application.Auth;

namespace MarketingKanban.Api.Realtime;

/// <summary>
/// The hub checks the cookie when a connection opens; a connection stays open after that. This closes the
/// ones whose session ended since (logout, new password, disabled, idle too long), so a tab left signed in
/// stops hearing board changes. The client's reconnect then needs a valid cookie like any request.
/// </summary>
public sealed class LiveSessions(BoardConnections connections, IServiceScopeFactory scopes, ILogger<LiveSessions> logger)
{
    /// <summary>Checks the open connections of one user, or of everyone, and closes those whose session no longer holds.</summary>
    public async Task<int> CloseEndedAsync(Guid? userId, CancellationToken ct)
    {
        var open = connections.WithSession(userId);
        if (open.Count == 0)
            return 0;
        // Its own scope: a singleton, called from requests and from the sweep.
        using var scope = scopes.CreateScope();
        var active = await scope.ServiceProvider.GetRequiredService<AuthService>()
            .ActiveSessionsAsync(open.Select(c => c.SessionId).Distinct().ToList(), ct);
        var closed = 0;
        foreach (var (sessionId, context) in open)
        {
            if (active.Contains(sessionId))
                continue;
            context.Abort();
            closed++;
        }
        if (closed > 0)
            logger.LogInformation("Closed {Count} live connections whose session ended", closed);
        return closed;
    }
}
