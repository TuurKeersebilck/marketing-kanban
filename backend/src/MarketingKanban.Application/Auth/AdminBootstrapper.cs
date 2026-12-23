using MarketingKanban.Application.Abstractions;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace MarketingKanban.Application.Auth;

/// <summary>
/// First run: with no users at all, create the first Workspace Admin from ADMIN_EMAIL. ADMIN_PASSWORD is theirs;
/// without one, and with Google set up (#200), they get an email with the link to connect their Google account.
/// Once any user exists this does nothing, so the env vars can stay or go. One exception, for that link: while
/// nobody has ever been able to sign in, a corrected ADMIN_EMAIL and an ADMIN_PASSWORD set later still count, or a
/// typo or a mail that never arrives would need a new database.
/// </summary>
public sealed class AdminBootstrapper(
    IAppDbContext db,
    IPasswordHasher<User> hasher,
    SignInSettings signIn,
    PasswordResetService links,
    TimeProvider time,
    ILogger<AdminBootstrapper> logger)
{
    public async Task RunAsync(string? email, string? password, string? displayName, CancellationToken cancellationToken)
    {
        if (await db.Users.AnyAsync(cancellationToken))
        {
            if (!string.IsNullOrWhiteSpace(email))
                await CorrectAsync(email.Trim(), password, cancellationToken);
            return;
        }

        var byLink = string.IsNullOrEmpty(password);
        if (string.IsNullOrWhiteSpace(email) || (byLink && !signIn.HasGoogle))
        {
            logger.LogWarning("No users exist yet. Set {Variables} and restart to create the first admin.",
                signIn.HasGoogle ? "ADMIN_EMAIL (with ADMIN_PASSWORD, or without to connect a Google account)" : "ADMIN_EMAIL and ADMIN_PASSWORD");
            return;
        }

        if (!byLink)
            PasswordRules.Validate(password!, "ADMIN_PASSWORD");

        var user = new User
        {
            Id = Guid.NewGuid(),
            EmailConfirmed = true,
            SecurityStamp = Guid.NewGuid().ToString("N"),
            DisplayName = string.IsNullOrWhiteSpace(displayName) ? "Admin" : displayName.Trim(),
            WorkspaceRole = WorkspaceRole.Admin,
            CreatedAt = time.GetUtcNow(),
        };
        SetAddress(user, email.Trim());
        if (!byLink)
            user.PasswordHash = hasher.HashPassword(user, password!);
        db.Users.Add(user);
        await db.SaveChangesAsync(cancellationToken);
        logger.LogInformation("Created the first Workspace Admin");

        if (byLink)
            await SendLinkAsync(user, cancellationToken);
    }

    /// <summary>Only for the one account this class made, before anyone connected it: no password, no Google account.</summary>
    private async Task CorrectAsync(string email, string? password, CancellationToken ct)
    {
        var users = await db.Users.OrderBy(u => u.CreatedAt).Take(2).ToListAsync(ct);
        if (users is not [{ PasswordHash: null, WorkspaceRole: WorkspaceRole.Admin } user] || await db.UserLogins.AnyAsync(ct))
            return;

        if (!string.IsNullOrEmpty(password))
        {
            PasswordRules.Validate(password, "ADMIN_PASSWORD");
            SetAddress(user, email);
            user.PasswordHash = hasher.HashPassword(user, password);
            await db.PasswordResetTokens.Where(t => t.UserId == user.Id).ExecuteDeleteAsync(ct); // the link isn't needed anymore
            await db.SaveChangesAsync(ct);
            logger.LogInformation("ADMIN_PASSWORD was set before the first Workspace Admin could sign in: it is their password now");
            return;
        }
        if (!signIn.HasGoogle || user.NormalizedEmail == PasswordRules.Normalize(email))
            return;

        SetAddress(user, email);
        await db.PasswordResetTokens.Where(t => t.UserId == user.Id).ExecuteDeleteAsync(ct); // sent to the wrong address
        await db.SaveChangesAsync(ct);
        logger.LogInformation("ADMIN_EMAIL changed before the first Workspace Admin connected: their address is updated");
        await SendLinkAsync(user, ct);
    }

    private async Task SendLinkAsync(User user, CancellationToken ct)
    {
        await links.SendFirstAdminLinkAsync(user.Email!, ct);
        logger.LogInformation("The first Workspace Admin gets an email to connect their Google account. If the link expires, \"Connect Google\" on the sign-in page sends a new one");
    }

    private static void SetAddress(User user, string email)
    {
        user.UserName = user.Email = email;
        user.NormalizedUserName = user.NormalizedEmail = PasswordRules.Normalize(email);
    }
}
