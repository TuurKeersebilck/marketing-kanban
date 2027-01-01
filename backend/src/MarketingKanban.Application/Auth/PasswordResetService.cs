using MarketingKanban.Application.Abstractions;
using MarketingKanban.Application.Email;
using MarketingKanban.Domain.Entities;
using MarketingKanban.Domain.Exceptions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace MarketingKanban.Application.Auth;

/// <summary>
/// The one-time link that lets the owner of a mailbox replace how they sign in: a new password, or a connected Google
/// account (#200, GoogleSignInService.ConnectAsync). The two are one kind of link: both prove the same mailbox, and
/// give the same thing, so asking for one ends the other and they share the hourly limit.
/// </summary>
public sealed class PasswordResetService(
    IAppDbContext db,
    EmailOutbox outbox,
    AppLinks links,
    IPasswordHasher<User> hasher,
    Branding branding,
    LoginThrottle throttle,
    Realtime.IBoardEvents events,
    TimeProvider time)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(1);
    /// <summary>Mails per account per hour: stops using the form to flood someone's inbox.</summary>
    public const int MaxPerHour = 3;

    /// <summary>
    /// Always succeeds from the caller's point of view: whether the email exists, is disabled or hit
    /// the hourly limit is never revealed. Only an enabled account gets a mail.
    /// </summary>
    public Task RequestPasswordAsync(string email, CancellationToken ct) => RequestAsync(email, LinkFor.Password, ct);

    /// <summary>The same, for a link that connects a Google account.</summary>
    public Task RequestGoogleAsync(string email, CancellationToken ct) => RequestAsync(email, LinkFor.Google, ct);

    /// <summary>
    /// The first Workspace Admin's way in when they get no password from the environment (AdminBootstrapper). Nobody
    /// asked for this mail in the app, so it says what it is, and it lasts as long as an invitation.
    /// </summary>
    public Task SendFirstAdminLinkAsync(string email, CancellationToken ct) => RequestAsync(email, LinkFor.FirstAdmin, ct);

    private enum LinkFor { Password, Google, FirstAdmin }

    private async Task RequestAsync(string email, LinkFor purpose, CancellationToken ct)
    {
        var normalized = PasswordRules.Normalize(email);
        var user = await db.Users.SingleOrDefaultAsync(u => u.NormalizedEmail == normalized && !u.IsDisabled, ct);
        if (user is null)
            return;

        var now = time.GetUtcNow();
        var recent = await db.PasswordResetTokens.CountAsync(t => t.UserId == user.Id && t.CreatedAt > now - TimeSpan.FromHours(1), ct);
        if (recent >= MaxPerHour)
            return;

        // The mail first: if building it fails, the user's previous link still works.
        var token = SecureTokens.Create();
        var reset = new PasswordResetToken
        {
            Id = Guid.NewGuid(), UserId = user.Id, TokenHash = SecureTokens.Hash(token), CreatedAt = now, ExpiresAt = now + (purpose == LinkFor.FirstAdmin ? Invites.InviteService.Lifetime : Lifetime),
        };
        var brand = await branding.GetAsync(ct);
        // What the link replaces is said only here, to the owner of the mailbox.
        var usesGoogle = await db.UserLogins.AnyAsync(l => l.UserId == user.Id, ct);
        var replaced = (purpose, usesGoogle, user.PasswordHash) switch
        {
            (LinkFor.Google, true, _) => "It replaces the Google account you use here now.",
            (LinkFor.Google, _, not null) => "From then on you sign in with Google, and your password here stops working.",
            (LinkFor.Password, true, _) => "You sign in with Google now. From then on you use the password instead.",
            _ => null,
        };
        string[] andReplaces = replaced is null ? [] : [replaced];
        var content = purpose switch
        {
            LinkFor.FirstAdmin => EmailTemplate.Render(brand, $"Set up your admin account for {brand.Name}",
            [
                $"{brand.Name} is ready, and you are its first Workspace Admin. Continue with the Google account of {user.Email} to sign in. The link works once, for 7 days.",
                "Did it expire? Choose \"Connect Google\" on the sign-in page to get a new one.",
            ],
            new EmailAction("Continue with Google", links.ConnectAccount(token)),
            "You get this email because your address was entered on the server as the first admin. If that's a mistake, ignore it."),
            LinkFor.Google => EmailTemplate.Render(brand, "Connect your Google account",
            [
                $"Someone asked to connect a Google account to your account in {brand.Name}. If that was you, continue with the button below and choose the Google account with this email address. The link works once, for one hour.",
                .. andReplaces,
            ],
            new EmailAction("Connect Google", links.ConnectAccount(token)),
            "If you didn't ask for this, ignore this email: nothing changes."),
            _ => EmailTemplate.Render(brand, "Reset your password",
            [
                "Someone asked to reset the password of your account. If that was you, choose a new password with the button below. The link works once, for one hour.",
                .. andReplaces,
            ],
            new EmailAction("Choose a new password", links.ResetPassword(token)),
            "If you didn't ask for this, ignore this email: nothing changes."),
        };

        // Only the newest link works. Expiring the old ones and saving the new one commit together.
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await EndOpenLinksAsync(db, user.Id, now, ct);
        db.PasswordResetTokens.Add(reset);
        await outbox.EnqueueAsync($"reset:{reset.Id}", user.Email!, content, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    /// <summary>
    /// The links this account still has open stop working: a newer one replaces them, or the password was changed in
    /// the app (#233). Inside the caller's transaction. Marked as used, not only expired: a request that is using the
    /// link right now compares the expiry with the time it started.
    /// </summary>
    public static Task EndOpenLinksAsync(IAppDbContext db, Guid userId, DateTimeOffset now, CancellationToken ct) =>
        db.PasswordResetTokens.Where(t => t.UserId == userId && t.UsedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.UsedAt, now), ct);

    /// <summary>Sets the new password, uses up the token and ends every session of the account.</summary>
    /// <returns>What stopped working with it, for the confirmation (#178).</returns>
    public async Task<EndedAccess> ResetAsync(string token, string newPassword, CancellationToken ct)
    {
        var hash = SecureTokens.Hash(token);
        var now = time.GetUtcNow();
        var invalid = new ValidationException("RESET_TOKEN_INVALID", "This reset link is invalid or has expired. Ask for a new one.");
        var userId = await db.PasswordResetTokens.Where(t => t.TokenHash == hash && t.UsedAt == null && t.ExpiresAt > now)
            .Select(t => (Guid?)t.UserId).SingleOrDefaultAsync(ct) ?? throw invalid;

        // Before claiming the token, so a rejected password leaves the link usable.
        PasswordRules.Validate(newPassword);

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // Atomic claim: of two requests with the same link, exactly one gets the row.
        var claimed = await ClaimAsync(token, now, ct);
        await db.HoldAccountAsync(userId, ct);
        var user = await db.Users.SingleOrDefaultAsync(u => u.Id == userId && !u.IsDisabled, ct);
        if (!claimed || user is null)
            throw invalid; // the transaction rolls back on dispose

        user.PasswordHash = hasher.HashPassword(user, newPassword);
        user.SecurityStamp = Guid.NewGuid().ToString("N");
        // One way in at a time (#214): whoever could use the connected Google account can't anymore.
        await db.UserLogins.Where(l => l.UserId == user.Id).ExecuteDeleteAsync(ct);
        await db.UserSessions.Where(s => s.UserId == user.Id).ExecuteDeleteAsync(ct);
        var ended = await db.EndOtherAccessAsync(user.Id, now, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        // The mailbox is proven: failed tries with the old password no longer block signing in with the new one.
        throttle.Reset(PasswordRules.Normalize(user.Email!));
        await events.SessionsEndedAsync(user.Id, CancellationToken.None);
        return ended;
    }

    /// <summary>Whose account an unused connect link is for.</summary>
    public async Task<Guid> FindOpenAsync(string token, CancellationToken ct)
    {
        var hash = SecureTokens.Hash(token);
        var now = time.GetUtcNow();
        return await db.PasswordResetTokens.Where(t => t.TokenHash == hash && t.UsedAt == null && t.ExpiresAt > now)
            .Select(t => (Guid?)t.UserId).SingleOrDefaultAsync(ct) ?? throw ConnectLinkInvalid();
    }

    /// <summary>Atomic, inside the caller's transaction: of two requests with the same link, exactly one gets true.</summary>
    internal async Task<bool> ClaimAsync(string token, DateTimeOffset now, CancellationToken ct)
    {
        var hash = SecureTokens.Hash(token);
        return await db.PasswordResetTokens.Where(t => t.TokenHash == hash && t.UsedAt == null && t.ExpiresAt > now)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.UsedAt, now), ct) == 1;
    }

    internal static ValidationException ConnectLinkInvalid() =>
        new("CONNECT_LINK_INVALID", "This link is invalid or has expired. Ask for a new one.");
}
