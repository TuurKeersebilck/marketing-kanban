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

        // Only the newest link works.
        await db.PasswordResetTokens.Where(t => t.UserId == user.Id && t.UsedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.ExpiresAt, now), ct);

        var token = SecureTokens.Create();
        var reset = new PasswordResetToken
        {
            Id = Guid.NewGuid(), UserId = user.Id, TokenHash = SecureTokens.Hash(token), CreatedAt = now, ExpiresAt = now + Lifetime,
        };
        db.PasswordResetTokens.Add(reset);

        var content = EmailTemplate.Render(Branding.WorkspaceName, "Reset your password",
        [
            "Someone asked to reset the password of your account. If that was you, choose a new password with the button below. The link works once, for one hour.",
        ],
        new EmailAction("Choose a new password", links.ResetPassword(token)),
        "If you didn't ask for this, ignore this email: your password stays the same.");
        await outbox.EnqueueAsync($"reset:{reset.Id}", user.Email!, content, ct);

        await db.SaveChangesAsync(ct);
    }

    /// <summary>Sets the new password, uses up the token and ends every session of the account.</summary>
    public async Task ResetAsync(string token, string newPassword, CancellationToken ct)
    {
        var hash = SecureTokens.Hash(token);
        var now = time.GetUtcNow();
        var reset = await db.PasswordResetTokens.SingleOrDefaultAsync(t => t.TokenHash == hash && t.UsedAt == null && t.ExpiresAt > now, ct);
        var user = reset is null ? null : await db.Users.SingleOrDefaultAsync(u => u.Id == reset.UserId && !u.IsDisabled, ct);
        if (reset is null || user is null)
            throw new ValidationException("RESET_TOKEN_INVALID", "This reset link is invalid or has expired. Ask for a new one.");

        PasswordRules.Validate(newPassword);

        user.PasswordHash = hasher.HashPassword(user, newPassword);
        user.SecurityStamp = Guid.NewGuid().ToString("N");
        reset.UsedAt = now;
        await db.UserSessions.Where(s => s.UserId == user.Id).ExecuteDeleteAsync(ct);
        await db.SaveChangesAsync(ct);
    }
}
