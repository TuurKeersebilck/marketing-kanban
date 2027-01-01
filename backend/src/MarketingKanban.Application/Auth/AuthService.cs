using MarketingKanban.Application.Abstractions;
using MarketingKanban.Application.Authorization;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;
using MarketingKanban.Domain.Exceptions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace MarketingKanban.Application.Auth;

public sealed record SignedIn(Guid UserId, Guid SessionId);

public sealed record MeDto(
    Guid Id,
    string Email,
    string DisplayName,
    WorkspaceRole WorkspaceRole,
    IReadOnlyList<Permission> WorkspacePermissions,
    /// <summary>IANA zone the workspace's dates live in (due dates, "today"): for overdue and due-soon.</summary>
    string WorkspaceTimeZone,
    /// <summary>The caller's profile picture (#139), null for initials.</summary>
    string? AvatarUrl,
    /// <summary>False for someone who signs in with Google: an account has one way in at a time (#214).</summary>
    bool HasPassword);

public sealed class AuthService(
    IAppDbContext db,
    IPasswordHasher<User> hasher,
    LoginThrottle throttle,
    ICurrentUser currentUser,
    IAccessService access,
    Realtime.IBoardEvents events,
    TimeProvider time)
{
    /// <summary>Sessions unused this long are gone; matches the cookie's sliding lifetime.</summary>
    public static readonly TimeSpan SessionIdleLifetime = TimeSpan.FromDays(14);
    private static readonly TimeSpan LastSeenResolution = TimeSpan.FromHours(1);

    // Verified against when the email is unknown, so both paths cost one hash check and take as long.
    private static readonly string DummyHash = new PasswordHasher<User>().HashPassword(new User(), Guid.NewGuid().ToString());

    /// <summary>
    /// Checks the credentials and opens a session. Unknown email, wrong password and disabled
    /// account all give the same 401, so responses never reveal whether an account exists.
    /// </summary>
    public async Task<SignedIn> LoginAsync(string email, string password, CancellationToken cancellationToken)
    {
        var normalized = PasswordRules.Normalize(email);
        if (throttle.IsBlocked(normalized))
            throw new TooManyRequestsException("TOO_MANY_ATTEMPTS", "Too many attempts. Try again in a few minutes.");

        var user = await db.Users.SingleOrDefaultAsync(u => u.NormalizedEmail == normalized, cancellationToken);
        var result = hasher.VerifyHashedPassword(user ?? new User(), user?.PasswordHash ?? DummyHash, password);

        if (user is not null && !user.IsDisabled && result != PasswordVerificationResult.Failed)
        {
            if (result == PasswordVerificationResult.SuccessRehashNeeded)
                user.PasswordHash = hasher.HashPassword(user, password); // saved with the session
            if (await StartSessionAsync(new ProvenUser(user.Id, user.SecurityStamp), cancellationToken) is { } signedIn)
            {
                throttle.Reset(normalized);
                return signedIn;
            }
        }
        throttle.RegisterFailure(normalized);
        throw new UnauthorizedException("INVALID_CREDENTIALS", "Email or password is incorrect.");
    }

    /// <summary>
    /// Opens a session for a user whose identity is already proven (password, Google, accepted invite). Null when the way in
    /// they used was replaced in the meantime, such as by a new password, or the account was disabled.
    /// </summary>
    public async Task<SignedIn?> StartSessionAsync(ProvenUser user, CancellationToken cancellationToken)
    {
        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken);
        if (!await db.HoldAccountAsync(user, cancellationToken))
            return null;
        var (userId, now) = (user.Id, time.GetUtcNow());
        // Housekeeping: drop this user's sessions that have expired anyway.
        await db.UserSessions
            .Where(s => s.UserId == userId && s.LastSeenAt < now - SessionIdleLifetime)
            .ExecuteDeleteAsync(cancellationToken);

        var session = new UserSession { Id = Guid.NewGuid(), UserId = userId, CreatedAt = now, LastSeenAt = now };
        db.UserSessions.Add(session);
        await db.SaveChangesAsync(cancellationToken);
        await tx.CommitAsync(cancellationToken);
        return new SignedIn(userId, session.Id);
    }

    /// <summary>Ends one session and its live connections. Unknown ids are ignored, so logout is always safe to repeat.</summary>
    public async Task LogoutAsync(Guid sessionId, CancellationToken cancellationToken)
    {
        var userId = await db.UserSessions.Where(s => s.Id == sessionId).Select(s => (Guid?)s.UserId)
            .SingleOrDefaultAsync(cancellationToken);
        await db.UserSessions.Where(s => s.Id == sessionId).ExecuteDeleteAsync(cancellationToken);
        if (userId is { } id)
            await events.SessionsEndedAsync(id, CancellationToken.None);
    }

    /// <summary>
    /// Which of these sessions still hold, by the rules of <see cref="IsSessionValidAsync"/>, for open live
    /// connections. Read-only: an open connection isn't activity, so it never keeps a session alive.
    /// </summary>
    public async Task<IReadOnlySet<Guid>> ActiveSessionsAsync(IReadOnlyCollection<Guid> sessionIds, CancellationToken ct)
    {
        var oldest = time.GetUtcNow() - SessionIdleLifetime;
        var active = await db.UserSessions
            .Where(s => sessionIds.Contains(s.Id) && !s.User.IsDisabled && s.LastSeenAt >= oldest)
            .Select(s => s.Id)
            .ToListAsync(ct);
        return active.ToHashSet();
    }

    /// <summary>
    /// Called on every authenticated request: the session must still exist, belong to this user,
    /// not be idle too long, and the user must be enabled.
    /// </summary>
    public async Task<bool> IsSessionValidAsync(Guid userId, Guid sessionId, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var session = await db.UserSessions
            .Where(s => s.Id == sessionId && s.UserId == userId && !s.User.IsDisabled)
            .Select(s => new { s.LastSeenAt })
            .SingleOrDefaultAsync(cancellationToken);

        if (session is null || now - session.LastSeenAt > SessionIdleLifetime)
            return false;

        if (now - session.LastSeenAt > LastSeenResolution)
            await db.UserSessions.Where(s => s.Id == sessionId)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.LastSeenAt, now), cancellationToken);

        return true;
    }

    public async Task<MeDto> GetMeAsync(CancellationToken cancellationToken)
    {
        var id = currentUser.UserId ?? throw new UnauthorizedException("UNAUTHORIZED", "You need to sign in.");
        var user = await db.Users.AsNoTracking()
            .Where(u => u.Id == id && !u.IsDisabled)
            .Select(u => new { u.Email, u.DisplayName, u.WorkspaceRole, u.HasAvatar, u.AvatarVersion, HasPassword = u.PasswordHash != null })
            .SingleOrDefaultAsync(cancellationToken)
            ?? throw new UnauthorizedException("UNAUTHORIZED", "You need to sign in.");

        var workspacePermissions = new List<Permission>();
        foreach (var p in Enum.GetValues<Permission>().Where(p => p.Scope() == PermissionScope.Workspace))
            if (await access.HasAsync(p, cancellationToken: cancellationToken))
                workspacePermissions.Add(p);

        var timeZone = await db.Workspaces.AsNoTracking().Where(w => w.Id == Workspace.SingletonId)
            .Select(w => w.TimeZone).SingleOrDefaultAsync(cancellationToken) ?? Workspace.DefaultTimeZone;

        return new MeDto(id, user.Email ?? "", user.DisplayName, user.WorkspaceRole, workspacePermissions, timeZone,
            User.AvatarUrlOf(id, user.HasAvatar, user.AvatarVersion), user.HasPassword);
    }
}
