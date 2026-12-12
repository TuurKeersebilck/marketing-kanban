using MarketingKanban.Application.Abstractions;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace MarketingKanban.Application.Auth;

/// <summary>
/// First run: with no users at all, create the first Workspace Admin from ADMIN_EMAIL and
/// ADMIN_PASSWORD. Once any user exists this does nothing, so the env vars can stay or go.
/// </summary>
public sealed class AdminBootstrapper(
    IAppDbContext db,
    IPasswordHasher<User> hasher,
    TimeProvider time,
    ILogger<AdminBootstrapper> logger)
{
    public async Task RunAsync(string? email, string? password, string? displayName, CancellationToken cancellationToken)
    {
        if (await db.Users.AnyAsync(cancellationToken))
            return;

        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrEmpty(password))
        {
            logger.LogWarning("No users exist yet. Set ADMIN_EMAIL and ADMIN_PASSWORD and restart to create the first admin.");
            return;
        }

        PasswordRules.Validate(password, "ADMIN_PASSWORD");

        var normalized = PasswordRules.Normalize(email);
        var user = new User
        {
            Id = Guid.NewGuid(),
            UserName = email.Trim(),
            NormalizedUserName = normalized,
            Email = email.Trim(),
            NormalizedEmail = normalized,
            EmailConfirmed = true,
            SecurityStamp = Guid.NewGuid().ToString("N"),
            DisplayName = string.IsNullOrWhiteSpace(displayName) ? "Admin" : displayName.Trim(),
            WorkspaceRole = WorkspaceRole.Admin,
            CreatedAt = time.GetUtcNow(),
        };
        user.PasswordHash = hasher.HashPassword(user, password);
        db.Users.Add(user);
        await db.SaveChangesAsync(cancellationToken);

        logger.LogInformation("Created the first Workspace Admin");
    }
}
