using MarketingKanban.Application.Abstractions;
using MarketingKanban.Domain.Entities;
using MarketingKanban.Domain.Exceptions;
using Microsoft.EntityFrameworkCore;

namespace MarketingKanban.Application.Auth;

/// <summary>Someone who just showed who they are: with a password, a Google account or an emailed link.</summary>
/// <param name="Stamp">The account's security stamp when they did. Every change of how they sign in gives it a new one.</param>
public sealed record ProvenUser(Guid Id, string? Stamp);

/// <summary>
/// Changing how someone signs in ends everything that was opened the old way, also what is being opened at that very moment (#277).
/// Both sides hold on to the same row, so one waits for the other:
/// <list type="bullet">
/// <item>Opening a session holds the account and looks whether the way in is still the one that was checked</item>
/// <item>Giving access from a session (an assistant, the calendar feed) holds that session</item>
/// <item>A change holds the account first, then ends the sessions, and then what was given from them. Keep that order: another
/// one lets something through, or makes two requests wait for each other</item>
/// </list>
/// All of it inside the caller's transaction. Someone who changes their own password gets a new session in it: the one they
/// had ends like the others, and a copy of it too (#279).
/// </summary>
internal static class WayIn
{
    /// <summary>For a change: nobody can finish signing in from here until it is done. False when the account is disabled by now.</summary>
    public static async Task<bool> HoldAccountAsync(this IAppDbContext db, Guid userId, CancellationToken ct) =>
        (await db.Database.SqlQuery<bool>($"""SELECT NOT "IsDisabled" AS "Value" FROM "Users" WHERE "Id" = {userId} FOR NO KEY UPDATE""").ToListAsync(ct)) is [true];

    /// <summary>For opening a session. False when the way in changed since they used it, or the account is disabled.</summary>
    public static async Task<bool> HoldAccountAsync(this IAppDbContext db, ProvenUser user, CancellationToken ct)
    {
        var stamps = await db.Database.SqlQuery<string>(
            $"""SELECT coalesce("SecurityStamp", '') AS "Value" FROM "Users" WHERE "Id" = {user.Id} AND NOT "IsDisabled" FOR NO KEY UPDATE""").ToListAsync(ct);
        return stamps.Count == 1 && stamps[0] == (user.Stamp ?? "");
    }

    /// <summary>A new session, for someone whose account is held. The caller commits.</summary>
    public static async Task<SignedIn> OpenSessionAsync(this IAppDbContext db, Guid userId, DateTimeOffset now, CancellationToken ct)
    {
        var session = new UserSession { Id = Guid.NewGuid(), UserId = userId, CreatedAt = now, LastSeenAt = now };
        db.UserSessions.Add(session);
        await db.SaveChangesAsync(ct);
        return new SignedIn(userId, session.Id);
    }

    /// <summary>For giving access from a session, which has to be there still.</summary>
    public static async Task HoldSessionAsync(this IAppDbContext db, Guid userId, Guid? sessionId, CancellationToken ct)
    {
        var sessions = await db.Database.SqlQuery<Guid>(
            $"""SELECT "Id" AS "Value" FROM "UserSessions" WHERE "Id" = {sessionId} AND "UserId" = {userId} FOR SHARE""").ToListAsync(ct);
        if (sessions.Count == 0)
            throw new UnauthorizedException("UNAUTHORIZED", "You need to sign in.");
    }
}
