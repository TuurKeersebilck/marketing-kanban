using MarketingKanban.Application.Auth;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;
using MarketingKanban.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;

namespace MarketingKanban.Tests.Infrastructure;

public static class TestUsers
{
    public const string Password = "correct horse battery";

    /// <summary>A user that can sign in with <see cref="Password"/>.</summary>
    public static async Task<User> AddAsync(AppDbContext db, string email, WorkspaceRole role = WorkspaceRole.Member,
        bool disabled = false, string password = Password)
    {
        var user = new User
        {
            Id = Guid.NewGuid(), UserName = email, NormalizedUserName = PasswordRules.Normalize(email),
            Email = email, NormalizedEmail = PasswordRules.Normalize(email), SecurityStamp = Guid.NewGuid().ToString("N"),
            DisplayName = email.Split('@')[0], WorkspaceRole = role, IsDisabled = disabled, CreatedAt = DateTimeOffset.UtcNow,
        };
        user.PasswordHash = new PasswordHasher<User>().HashPassword(user, password);
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user;
    }
}
