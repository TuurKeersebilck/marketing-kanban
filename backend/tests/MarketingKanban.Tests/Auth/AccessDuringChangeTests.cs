using System.Net;
using System.Net.Http.Json;
using MarketingKanban.Application.Auth;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;
using MarketingKanban.Infrastructure.Persistence;
using MarketingKanban.Tests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;

namespace MarketingKanban.Tests.Auth;

/// <summary>
/// Changing how someone signs in ends everything that was opened the old way. Also what is being opened at that very moment (#277):
/// it is refused, or the change waits for it and ends it too. The two halves of each race are played here with a transaction
/// that stops just before it is final.
/// </summary>
[Collection(DatabaseCollection.Name)]
public class AccessDuringChangeTests(PostgresFixture fixture) : DatabaseTestBase(fixture)
{
    private sealed class Factory(string cs) : ApiFactory(cs)
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureServices(services => services.AddTestAuthentication());
        }
    }

    private const string NewPassword = "a brand new password";
    private Factory? _api;
    private Factory Api => _api ??= CreateApi(cs => new Factory(cs));

    private Task<HttpResponseMessage> LoginAsync(string password) =>
        Api.CreateClient().PostAsJsonAsync("/api/auth/login", new { email = "ann@example.test", password });

    /// <summary>What a password change does to the account, not final yet.</summary>
    internal static async Task ChangeAsync(AppDbContext db, User user)
    {
        var hash = new Microsoft.AspNetCore.Identity.PasswordHasher<User>().HashPassword(user, NewPassword);
        await db.Users.Where(u => u.Id == user.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.PasswordHash, hash).SetProperty(u => u.SecurityStamp, "changed"));
        await db.UserSessions.Where(s => s.UserId == user.Id).ExecuteDeleteAsync();
        await db.UserLogins.Where(l => l.UserId == user.Id).ExecuteDeleteAsync();
    }

    [Fact]
    public async Task Signing_in_with_the_old_password_during_the_change_is_refused()
    {
        var ann = await TestUsers.AddAsync(NewContext(), "ann@example.test");
        var change = NewContext();
        await using var tx = await change.Database.BeginTransactionAsync();
        await ChangeAsync(change, ann);
        var signingIn = LoginAsync(TestUsers.Password); // the old one is still right when it is checked
        await WaitingForLockAsync();
        await tx.CommitAsync();

        var refused = await signingIn;
        Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
        Assert.Contains("INVALID_CREDENTIALS", await refused.Content.ReadAsStringAsync()); // like any wrong password
        Assert.Equal(0, await NewContext().UserSessions.CountAsync());
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(NewPassword)).StatusCode);
    }

    [Theory]
    [InlineData("change")]
    [InlineData("reset")]
    [InlineData("disable")]
    public async Task A_change_waits_for_someone_signing_in_and_ends_that_too(string how)
    {
        var ann = await TestUsers.AddAsync(NewContext(), "ann@example.test");
        var admin = await TestUsers.AddAsync(NewContext(), "admin@example.test", WorkspaceRole.Admin);
        var token = SecureTokens.Create();
        var db = NewContext();
        db.PasswordResetTokens.Add(new PasswordResetToken { Id = Guid.NewGuid(), UserId = ann.Id, TokenHash = SecureTokens.Hash(token), CreatedAt = DateTimeOffset.UtcNow, ExpiresAt = DateTimeOffset.UtcNow.AddHours(1) });
        await db.SaveChangesAsync();

        var signingIn = NewContext();
        await using var tx = await signingIn.Database.BeginTransactionAsync();
        await signingIn.Database.ExecuteSqlAsync($"""SELECT 1 FROM "Users" WHERE "Id" = {ann.Id} FOR NO KEY UPDATE""");
        var opened = await TestUsers.AddSessionAsync(signingIn, ann);
        var changing = how switch
        {
            "change" => Api.CreateClient().As(ann.Id).PostAsJsonAsync("/api/auth/change-password", new { currentPassword = TestUsers.Password, newPassword = NewPassword }),
            "reset" => Api.CreateClient().PostAsJsonAsync("/api/auth/reset-password", new { token, password = NewPassword }),
            _ => Api.CreateClient().As(admin.Id).PostAsync($"/api/users/{ann.Id}/disable", null),
        };
        await WaitingForLockAsync();
        await tx.CommitAsync();

        var changed = await changing;
        Assert.True(changed.IsSuccessStatusCode, await changed.Content.ReadAsStringAsync());
        Assert.False(await NewContext().UserSessions.AnyAsync(s => s.Id == opened));
        Assert.Equal(how == "change" ? 1 : 0, await NewContext().UserSessions.CountAsync()); // the new one of who changed it (#279)
    }

    [Fact]
    public async Task An_account_that_is_being_disabled_keeps_its_password()
    {
        var ann = await TestUsers.AddAsync(NewContext(), "ann@example.test");
        var disabling = NewContext();
        await using var tx = await disabling.Database.BeginTransactionAsync();
        await disabling.Users.Where(u => u.Id == ann.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.IsDisabled, true));
        var changing = Api.CreateClient().As(ann.Id).PostAsJsonAsync("/api/auth/change-password", new { currentPassword = TestUsers.Password, newPassword = NewPassword });
        await WaitingForLockAsync();
        await tx.CommitAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, (await changing).StatusCode);
        Assert.Equal(ann.PasswordHash, await NewContext().Users.Select(u => u.PasswordHash).SingleAsync());
    }
}
