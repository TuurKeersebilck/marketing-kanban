using MarketingKanban.Application.Abstractions;
using Microsoft.EntityFrameworkCore;

namespace MarketingKanban.Application.Auth;

internal static class AssistantAccess
{
    /// <summary>
    /// Disconnects the user's AI assistants (#156), whenever the way they sign in changes. Part of the caller's
    /// transaction. Counts the ones that still worked, for the confirmation (#178): not an unfinished approval,
    /// not one that expired.
    /// </summary>
    public static async Task<int> DisconnectAssistantsAsync(this IAppDbContext db, Guid userId, DateTimeOffset now, CancellationToken ct)
    {
        var connections = db.McpConnections.Where(c => c.UserId == userId);
        var working = await connections.Where(c => c.RefreshTokenHash != null && c.RefreshExpiresAt > now).ExecuteDeleteAsync(ct);
        await connections.ExecuteDeleteAsync(ct);
        return working;
    }
}
