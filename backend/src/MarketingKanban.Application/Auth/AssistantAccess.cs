using MarketingKanban.Application.Abstractions;
using MarketingKanban.Application.Calendars;
using Microsoft.EntityFrameworkCore;

namespace MarketingKanban.Application.Auth;

/// <summary>What stopped working because the way someone signs in changed: they have to set it up again themselves.</summary>
/// <param name="Assistants">Connected AI assistants that still worked.</param>
/// <param name="CalendarFeed">They had a calendar feed.</param>
public sealed record EndedAccess(int Assistants, bool CalendarFeed);

internal static class AssistantAccess
{
    /// <summary>Everything besides sessions that gets in without signing in. Part of the caller's transaction.</summary>
    public static async Task<EndedAccess> EndOtherAccessAsync(this IAppDbContext db, Guid userId, DateTimeOffset now, CancellationToken ct) =>
        new(await db.DisconnectAssistantsAsync(userId, now, ct), await db.EndCalendarFeedAsync(userId, ct));

    /// <summary>
    /// Disconnects the user's AI assistants (#156), whenever the way they sign in changes. Part of the caller's
    /// transaction. Counts the ones that still worked, for the confirmation (#178): not an unfinished approval,
    /// not one that expired.
    /// </summary>
    private static async Task<int> DisconnectAssistantsAsync(this IAppDbContext db, Guid userId, DateTimeOffset now, CancellationToken ct)
    {
        var connections = db.McpConnections.Where(c => c.UserId == userId);
        var working = await connections.Where(c => c.RefreshTokenHash != null && c.RefreshExpiresAt > now).ExecuteDeleteAsync(ct);
        await connections.ExecuteDeleteAsync(ct);
        return working;
    }
}
