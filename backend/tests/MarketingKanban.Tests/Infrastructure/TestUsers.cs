using MarketingKanban.Application.Auth;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;
using MarketingKanban.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace MarketingKanban.Tests.Infrastructure;

public static class TestUsers
{
    public const string Password = "correct horse battery";

    /// <summary>The same way of hashing as the app, but one round of it.</summary>
    public const int HashIterations = 1;

    private static readonly PasswordHasher<User> Hasher = new(Options.Create(new PasswordHasherOptions { IterationCount = HashIterations }));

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
        user.PasswordHash = Hasher.HashPassword(user, password);
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user;
    }

    /// <summary>A sign-in of theirs, for <see cref="TestAuthentication.SessionHeader"/>.</summary>
    public static async Task<Guid> AddSessionAsync(AppDbContext db, User user)
    {
        var session = new UserSession { Id = Guid.NewGuid(), UserId = user.Id, CreatedAt = DateTimeOffset.UtcNow, LastSeenAt = DateTimeOffset.UtcNow };
        db.UserSessions.Add(session);
        await db.SaveChangesAsync();
        return session.Id;
    }
}
