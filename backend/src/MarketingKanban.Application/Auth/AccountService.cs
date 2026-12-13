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
    Realtime.IBoardEvents events)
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
    /// A wrong one counts towards a lockout like signing in has (its own counter). Every other session ends; the one
    /// making the change (<paramref name="keepSessionId"/>) stays signed in.
    /// </summary>
    public async Task ChangePasswordAsync(string currentPassword, string newPassword, Guid? keepSessionId, CancellationToken ct)
    {
        var user = await CallerAsync(ct);
        // Its own key, not the login one: someone at an unlocked computer guessing here must not
        // lock the owner out of signing in elsewhere. Still 5 tries per 15 minutes.
        var key = "change-password:" + user.Id;
        if (throttle.IsBlocked(key))
            throw new TooManyRequestsException("TOO_MANY_ATTEMPTS", "Too many attempts. Try again in a few minutes.");

        // 400 with a field error, not 401: a 401 means "signed out" to the app, which would end the session.
        if (hasher.VerifyHashedPassword(user, user.PasswordHash ?? "", currentPassword) == PasswordVerificationResult.Failed)
        {
            throttle.RegisterFailure(key);
            throw new ValidationException("VALIDATION_FAILED", "Some fields are invalid.",
                new Dictionary<string, string[]> { ["currentPassword"] = ["This is not your current password."] });
        }
        PasswordRules.Validate(newPassword, "newPassword");

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        user.PasswordHash = hasher.HashPassword(user, newPassword);
        user.SecurityStamp = Guid.NewGuid().ToString("N");
        await db.UserSessions.Where(s => s.UserId == user.Id && s.Id != keepSessionId).ExecuteDeleteAsync(ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        throttle.Reset(key);
        await events.SessionsEndedAsync(user.Id, CancellationToken.None);
    }

    private async Task<User> CallerAsync(CancellationToken ct)
    {
        var id = currentUser.UserId ?? throw new UnauthorizedException("UNAUTHORIZED", "You need to sign in.");
        return await db.Users.SingleOrDefaultAsync(u => u.Id == id && !u.IsDisabled, ct)
            ?? throw new UnauthorizedException("UNAUTHORIZED", "You need to sign in.");
    }
}
