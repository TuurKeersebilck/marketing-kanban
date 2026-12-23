using MarketingKanban.Application.Auth;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Exceptions;
using MarketingKanban.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace MarketingKanban.Tests.Auth;

public class LoginThrottleTests
{
    [Fact]
    public void Blocks_after_max_failures_and_frees_after_the_window()
    {
        var time = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var throttle = new LoginThrottle(time);

        for (var i = 0; i < LoginThrottle.MaxFailures - 1; i++) throttle.RegisterFailure("A");
        Assert.False(throttle.IsBlocked("A"));
        throttle.RegisterFailure("A");
        Assert.True(throttle.IsBlocked("A"));
        Assert.False(throttle.IsBlocked("B"));

        time.Advance(LoginThrottle.Window);
        Assert.False(throttle.IsBlocked("A"));
    }

    [Fact]
    public void A_successful_login_resets_the_count()
    {
        var throttle = new LoginThrottle(new FakeTimeProvider(DateTimeOffset.UtcNow));
        for (var i = 0; i < LoginThrottle.MaxFailures - 1; i++) throttle.RegisterFailure("A");

        throttle.Reset("A");
        throttle.RegisterFailure("A");

        Assert.False(throttle.IsBlocked("A"));
    }
}

[Collection(DatabaseCollection.Name)]
public class AdminBootstrapperTests(PostgresFixture fixture) : DatabaseTestBase(fixture)
{
    private ApiFactory? _api;

    /// <summary>As the app builds it, in a scope of its own like at startup.</summary>
    private AdminBootstrapper Bootstrapper() =>
        (_api ??= CreateApi()).Services.CreateScope().ServiceProvider.GetRequiredService<AdminBootstrapper>();

    [Fact]
    public async Task Creates_the_first_admin_when_there_are_no_users()
    {
        await Bootstrapper().RunAsync(" Owner@Example.test ", "a long enough password", "Owner", default);

        var user = Assert.Single(NewContext().Users);
        Assert.Equal(WorkspaceRole.Admin, user.WorkspaceRole);
        Assert.Equal("OWNER@EXAMPLE.TEST", user.NormalizedEmail);
        Assert.Equal("Owner", user.DisplayName);
        Assert.NotEqual("a long enough password", user.PasswordHash);
    }

    [Fact]
    public async Task Does_nothing_once_a_user_exists()
    {
        await TestUsers.AddAsync(Db, "member@example.test");

        await Bootstrapper().RunAsync("owner@example.test", "a long enough password", null, default);

        Assert.Equal("member@example.test", Assert.Single(NewContext().Users).Email);
    }

    [Fact]
    public async Task Without_env_vars_it_creates_nobody()
    {
        await Bootstrapper().RunAsync(null, null, null, default);

        Assert.Empty(NewContext().Users);
    }

    [Fact]
    public async Task A_short_password_is_refused()
    {
        await Assert.ThrowsAsync<ValidationException>(() => Bootstrapper().RunAsync("owner@example.test", "short", null, default));
        Assert.Empty(NewContext().Users);
    }

    [Fact]
    public async Task The_bootstrapped_admin_can_sign_in()
    {
        await Bootstrapper().RunAsync("owner@example.test", "a long enough password", null, default);
        var client = CreateApi().CreateClient(new() { BaseAddress = new Uri("https://localhost") });

        var response = await client.PostAsync("/api/auth/login",
            System.Net.Http.Json.JsonContent.Create(new { email = "owner@example.test", password = "a long enough password" }));

        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Two_accounts_cant_share_an_email()
    {
        await TestUsers.AddAsync(Db, "member@example.test");

        await Assert.ThrowsAsync<Microsoft.EntityFrameworkCore.DbUpdateException>(
            () => TestUsers.AddAsync(NewContext(), "MEMBER@example.test"));
    }
}
