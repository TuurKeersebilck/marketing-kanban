using MarketingKanban.Application.Abstractions;
using MarketingKanban.Domain.Entities;
using MarketingKanban.Domain.Exceptions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace MarketingKanban.Application.Auth;

/// <summary>
/// Settings → Account (#87): the signed-in user changes their own name and password. Always the caller
/// from <see cref="ICurrentUser"/>; the email stays as it is (changing it would need a confirmation mail).
/// </summary>
public sealed class AccountService(
    IAppDbContext db,
    IPasswordHasher<User> hasher,
    LoginThrottle throttle,
    ICurrentUser currentUser,
    Realtime.IBoardEvents events,
    TimeProvider time)
{
    public const int MaxDisplayNameLength = 100;

    public async Task UpdateProfileAsync(string displayName, CancellationToken ct)
    {
        displayName = displayName.Trim();
        if (displayName.Length is 0 or > MaxDisplayNameLength)
            throw new ValidationException("VALIDATION_FAILED", "Some fields are invalid.",
                new Dictionary<string, string[]> { ["displayName"] = [$"Use 1 to {MaxDisplayNameLength} characters."] });

        var user = await CallerAsync(ct);
        user.DisplayName = displayName;
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Needs the current password, so an unlocked computer or a stolen session can't lock the owner out.
    /// A wrong one counts towards a lockout like signing in has (its own counter). Every session ends, and the
    /// device making the change gets a new one (#279). A link asked for earlier stops working (#233).
    /// </summary>
    /// <returns>What stopped working with it, for the confirmation (#178), and the new session.</returns>
    public async Task<(EndedAccess Ended, SignedIn SignedIn)> ChangePasswordAsync(string currentPassword, string newPassword, CancellationToken ct)
    {
        var user = await CallerAsync(ct);
        // Its own key, not the login one: someone at an unlocked computer guessing here must not
        // lock the owner out of signing in elsewhere. Still 5 tries per 15 minutes.
        var key = "change-password:" + user.Id;
        if (throttle.IsBlocked(key))
            throw new TooManyRequestsException("TOO_MANY_ATTEMPTS", "Too many attempts. Try again in a few minutes.");

        // Signs in with Google (#200): there is no current one to give.
        if (user.PasswordHash is null)
            throw new ValidationException("NO_PASSWORD_YET", "You sign in with Google and have no password. Ask for a link to choose one in Settings, Profile.");

        // 400 with a field error, not 401: a 401 means "signed out" to the app, which would end the session.
        if (hasher.VerifyHashedPassword(user, user.PasswordHash ?? "", currentPassword) == PasswordVerificationResult.Failed)
        {
            throttle.RegisterFailure(key);
            throw new ValidationException("VALIDATION_FAILED", "Some fields are invalid.",
                new Dictionary<string, string[]> { ["currentPassword"] = ["This is not your current password."] });
        }
        PasswordRules.Validate(newPassword, "newPassword");

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await PasswordResetService.EndOpenLinksAsync(db, user.Id, time.GetUtcNow(), ct);
        if (!await db.HoldAccountAsync(user.Id, ct))
            throw new UnauthorizedException("UNAUTHORIZED", "You need to sign in."); // disabled just now: its password stays
        await db.UserSessions.Where(s => s.UserId == user.Id).ExecuteDeleteAsync(ct);
        var ended = await db.EndOtherAccessAsync(user.Id, time.GetUtcNow(), ct);
        // Only over the password that was just checked. A link used at this very moment replaced it (maybe with a Google
        // account) and ended every session, this one too: a password on top would be a second way in.
        var (checkedHash, newHash, stamp) = (user.PasswordHash, hasher.HashPassword(user, newPassword), Guid.NewGuid().ToString("N"));
        if (await db.Users.Where(u => u.Id == user.Id && u.PasswordHash == checkedHash)
                .ExecuteUpdateAsync(s => s.SetProperty(u => u.PasswordHash, newHash).SetProperty(u => u.SecurityStamp, stamp), ct) != 1)
            throw new UnauthorizedException("UNAUTHORIZED", "You need to sign in.");
        var signedIn = await db.OpenSessionAsync(user.Id, time.GetUtcNow(), ct);
        await tx.CommitAsync(ct);
        throttle.Reset(key);
        await events.SessionsEndedAsync(user.Id, CancellationToken.None);
        return (ended, signedIn);
    }

    /// <summary>The app scales a picture to 256 px before upload (a few dozen KB); this only stops abuse.</summary>
    public const int MaxAvatarBytes = 512 * 1024;

    /// <summary>
    /// The caller's profile picture (#139). The type comes from the file's first bytes (png, jpeg, webp), never from
    /// the name or the client's content type; the version goes up so every cached copy of the old one is passed by.
    /// </summary>
    public async Task SetAvatarAsync(Stream content, long length, CancellationToken ct)
    {
        if (length > MaxAvatarBytes) throw AvatarInvalid("The picture can be at most 512 KB.");
        using var buffer = new MemoryStream();
        await content.CopyToAsync(buffer, ct);
        if (buffer.Length is 0 or > MaxAvatarBytes)
            throw AvatarInvalid(buffer.Length == 0 ? "The file is empty." : "The picture can be at most 512 KB.");
        var bytes = buffer.ToArray();
        var type = Workspaces.WorkspaceService.SniffImageType(bytes) ?? throw AvatarInvalid("Use a PNG, JPEG or WebP image.");

        var id = currentUser.UserId ?? throw new UnauthorizedException("UNAUTHORIZED", "You need to sign in.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // One statement bumps the version and locks the user's row: a second upload at the same moment (double click,
        // two tabs) waits for this one, then gets its own version and finds the picture row to update.
        if (await db.Users.Where(u => u.Id == id && !u.IsDisabled).ExecuteUpdateAsync(s => s
                .SetProperty(u => u.HasAvatar, true)
                .SetProperty(u => u.AvatarVersion, u => u.AvatarVersion + 1), ct) == 0)
            throw new UnauthorizedException("UNAUTHORIZED", "You need to sign in.");
        var avatar = await db.UserAvatars.SingleOrDefaultAsync(a => a.UserId == id, ct);
        if (avatar is null) db.UserAvatars.Add(avatar = new UserAvatar { UserId = id });
        avatar.Content = bytes;
        avatar.ContentType = type;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    /// <summary>Back to initials, in one transaction with the version bump. Removing when there is none changes nothing.</summary>
    public async Task RemoveAvatarAsync(CancellationToken ct)
    {
        var id = currentUser.UserId ?? throw new UnauthorizedException("UNAUTHORIZED", "You need to sign in.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (await db.Users.Where(u => u.Id == id && !u.IsDisabled && u.HasAvatar).ExecuteUpdateAsync(s => s
                .SetProperty(u => u.HasAvatar, false)
                .SetProperty(u => u.AvatarVersion, u => u.AvatarVersion + 1), ct) == 0)
            return;
        await db.UserAvatars.Where(a => a.UserId == id).ExecuteDeleteAsync(ct);
        await tx.CommitAsync(ct);
    }

    /// <summary>
    /// Anyone's picture, for every signed-in user. The URL holds the user's id, a GUID a caller only learns where
    /// the app already shows that person to them (boards they share, user lookup), so this reveals no one new.
    /// A disabled user keeps theirs on old assignments and comments.
    /// </summary>
    public async Task<(byte[] Content, string ContentType, int Version)> GetAvatarAsync(Guid userId, CancellationToken ct)
    {
        var found = await db.UserAvatars.AsNoTracking().Where(a => a.UserId == userId)
            .Join(db.Users, a => a.UserId, u => u.Id, (a, u) => new { a.Content, a.ContentType, u.AvatarVersion })
            .SingleOrDefaultAsync(ct);
        return found is null
            ? throw new NotFoundException("AVATAR_NOT_FOUND", "This person has no profile picture.")
            : (found.Content, found.ContentType, found.AvatarVersion);
    }

    public static ValidationException AvatarInvalid(string message) =>
        new("AVATAR_INVALID", message, new Dictionary<string, string[]> { ["avatar"] = [message] });

    private async Task<User> CallerAsync(CancellationToken ct)
    {
        var id = currentUser.UserId ?? throw new UnauthorizedException("UNAUTHORIZED", "You need to sign in.");
        return await db.Users.SingleOrDefaultAsync(u => u.Id == id && !u.IsDisabled, ct)
            ?? throw new UnauthorizedException("UNAUTHORIZED", "You need to sign in.");
    }
}
