using MarketingKanban.Application.Abstractions;
using MarketingKanban.Application.Email;
using MarketingKanban.Domain.Entities;
using MarketingKanban.Domain.Exceptions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace MarketingKanban.Application.Auth;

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
    /// <summary>Reset mails per account per hour: stops using the form to flood someone's inbox.</summary>
    public const int MaxPerHour = 3;

    /// <summary>
    /// Always succeeds from the caller's point of view: whether the email exists, is disabled or hit
    /// the hourly limit is never revealed. Only an enabled account gets a mail.
    /// </summary>
    public async Task RequestAsync(string email, CancellationToken ct)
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
            Id = Guid.NewGuid(), UserId = user.Id, TokenHash = SecureTokens.Hash(token), CreatedAt = now, ExpiresAt = now + Lifetime,
        };
        var content = EmailTemplate.Render(await branding.GetAsync(ct), "Reset your password",
        [
            "Someone asked to reset the password of your account. If that was you, choose a new password with the button below. The link works once, for one hour.",
        ],
        new EmailAction("Choose a new password", links.ResetPassword(token)),
        "If you didn't ask for this, ignore this email: your password stays the same.");

        // Only the newest link works. Expiring the old ones and saving the new one commit together.
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.PasswordResetTokens.Where(t => t.UserId == user.Id && t.UsedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.ExpiresAt, now), ct);
        db.PasswordResetTokens.Add(reset);
        await outbox.EnqueueAsync($"reset:{reset.Id}", user.Email!, content, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    /// <summary>Sets the new password, uses up the token and ends every session of the account.</summary>
    /// <returns>How many connected AI assistants it disconnected, for the confirmation (#178).</returns>
    public async Task<int> ResetAsync(string token, string newPassword, CancellationToken ct)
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
        var claimed = await db.PasswordResetTokens
            .Where(t => t.TokenHash == hash && t.UsedAt == null && t.ExpiresAt > now)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.UsedAt, now), ct);
        var user = await db.Users.SingleOrDefaultAsync(u => u.Id == userId && !u.IsDisabled, ct);
        if (claimed != 1 || user is null)
            throw invalid; // the transaction rolls back on dispose

        user.PasswordHash = hasher.HashPassword(user, newPassword);
        user.SecurityStamp = Guid.NewGuid().ToString("N");
        await db.UserSessions.Where(s => s.UserId == user.Id).ExecuteDeleteAsync(ct);
        // Connected AI assistants too (#156). The ones that still worked first, for the count: not an unfinished
        // approval, not one that expired.
        var connections = db.McpConnections.Where(c => c.UserId == user.Id);
        var assistants = await connections.Where(c => c.RefreshTokenHash != null && c.RefreshExpiresAt > now).ExecuteDeleteAsync(ct);
        await connections.ExecuteDeleteAsync(ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        // The mailbox is proven: failed tries with the old password no longer block signing in with the new one.
        throttle.Reset(PasswordRules.Normalize(user.Email!));
        await events.SessionsEndedAsync(user.Id, CancellationToken.None);
        return assistants;
    }
}
