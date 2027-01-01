using MarketingKanban.Application.Abstractions;
using MarketingKanban.Application.Auth;
using MarketingKanban.Application.Authorization;
using MarketingKanban.Application.Tickets;
using MarketingKanban.Domain.Entities;
using MarketingKanban.Domain.Exceptions;
using Microsoft.EntityFrameworkCore;

namespace MarketingKanban.Application.Calendars;

/// <param name="Since">When the address was made; null while the feed is off.</param>
public sealed record CalendarFeedDto(DateTimeOffset? Since);

/// <param name="Address">Only in this answer: the secret in it isn't kept.</param>
public sealed record NewCalendarFeedDto(string Address, DateTimeOffset Since);

/// <summary>
/// The due dates of someone's open tickets for their own calendar (business-rules#Calendar feed, #260). A calendar can't sign
/// in, so the address itself is the key. What it gives is as little as possible: titles and dates.
/// </summary>
public sealed class CalendarFeedService(IAppDbContext db, ICurrentUser currentUser, TimeProvider time, AppLinks links)
{
    /// <summary>Where calendars read. Everything behind it is secret, and stays out of the logs (HideFeedAddresses, nginx).</summary>
    public const string Path = "/api/calendar/feed/";

    public async Task<CalendarFeedDto> GetAsync(CancellationToken ct)
    {
        var me = currentUser.UserId!.Value;
        return new CalendarFeedDto(await db.CalendarFeeds.Where(f => f.UserId == me).Select(f => (DateTimeOffset?)f.CreatedAt).SingleOrDefaultAsync(ct));
    }

    /// <summary>
    /// Switches the feed on, or replaces its address: the one before stops at once. Holds on to the sign-in it is asked with:
    /// a password change at this moment either waits and ends this address too, or was first and then this is refused.
    /// Otherwise someone with a copy of the session could keep an address that outlives it.
    /// </summary>
    public async Task<NewCalendarFeedDto> MakeAddressAsync(Guid? sessionId, CancellationToken ct)
    {
        var me = currentUser.UserId!.Value;
        var token = SecureTokens.Create();
        var (hash, now) = (SecureTokens.Hash(token), time.GetUtcNow());
        var address = links.Absolute($"{Path}{token}.ics"); // first: without APP_URL nothing may change
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var signedIn = await db.Database.SqlQuery<Guid>(
            $"""SELECT "Id" AS "Value" FROM "UserSessions" WHERE "Id" = {sessionId} AND "UserId" = {me} FOR SHARE""").ToListAsync(ct);
        if (signedIn.Count == 0)
            throw new UnauthorizedException("UNAUTHORIZED", "You need to sign in.");
        if (await ReplaceAsync(me, hash, now, ct) == 0)
        {
            db.CalendarFeeds.Add(new CalendarFeed { UserId = me, TokenHash = hash, CreatedAt = now });
            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException ex) when (db.IsUniqueViolation(ex))
            {
                await ReplaceAsync(me, hash, now, ct); // switched on in another tab at this moment: the last one counts
            }
        }
        await tx.CommitAsync(ct);
        return new NewCalendarFeedDto(address, now);
    }

    private Task<int> ReplaceAsync(Guid userId, string hash, DateTimeOffset now, CancellationToken ct) =>
        db.CalendarFeeds.Where(f => f.UserId == userId)
            .ExecuteUpdateAsync(s => s.SetProperty(f => f.TokenHash, hash).SetProperty(f => f.CreatedAt, now), ct);

    public Task TurnOffAsync(CancellationToken ct) => db.EndCalendarFeedAsync(currentUser.UserId!.Value, ct);

    /// <summary>The feed behind a token. Unknown, replaced, switched off and disabled all look the same from outside.</summary>
    public async Task<string> ReadAsync(string token, CancellationToken ct)
    {
        var hash = SecureTokens.Hash(token);
        var owner = await db.CalendarFeeds.Where(f => f.TokenHash == hash && !f.User.IsDisabled).Select(f => (Guid?)f.UserId).SingleOrDefaultAsync(ct)
            ?? throw new NotFoundException("CALENDAR_FEED_NOT_FOUND", "This calendar doesn't exist any more.");
        var days = await MyTasks.Of(db, Assignees.BoardsSeenBy(db, owner), owner).Where(t => t.DueDate != null)
            .OrderBy(t => t.DueDate).ThenBy(t => t.Id)
            .Select(t => new CalendarDay(t.Id, t.Title, t.DueDate!.Value)).ToListAsync(ct);
        return CalendarText.Of("My tasks", days, time.GetUtcNow());
    }
}

internal static class CalendarFeedAccess
{
    /// <summary>
    /// Ends the user's feed, with whatever else ends when the way they sign in changes. Part of the caller's transaction,
    /// and after it deleted the sessions: that waits for an address that is being made. True when there was one: their
    /// calendar stops following without saying so, so the app has to.
    /// </summary>
    public static async Task<bool> EndCalendarFeedAsync(this IAppDbContext db, Guid userId, CancellationToken ct) =>
        await db.CalendarFeeds.Where(f => f.UserId == userId).ExecuteDeleteAsync(ct) > 0;
}
