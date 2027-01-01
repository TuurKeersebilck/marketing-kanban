using System.Net;
using System.Net.Http.Json;
using MarketingKanban.Api.Authorization;
using MarketingKanban.Application.Auth;
using MarketingKanban.Tests.Infrastructure;
using MarketingKanban.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace MarketingKanban.Tests.Invites;

[Collection(DatabaseCollection.Name)]
public class PasswordResetTests(PostgresFixture fixture) : EmailLinkTestBase(fixture)
{
    private const string NewPassword = "a brand new password";

    // These tests replay real session cookies, so the cookie must stay the default scheme.
    protected override bool UseTestAuth => false;

    private Task<HttpResponseMessage> Forgot(string email) =>
        Anonymous().PostAsJsonAsync("/api/auth/forgot-password", new { email });

    private Task<HttpResponseMessage> Reset(string token, string password = NewPassword) =>
        Anonymous().PostAsJsonAsync("/api/auth/reset-password", new { token, password });

    private Task<HttpResponseMessage> Login(string password) =>
        Anonymous().PostAsJsonAsync("/api/auth/login", new { email = "member@example.test", password });

    [Fact]
    public async Task The_full_reset_flow_changes_the_password_and_ends_sessions()
    {
        await TestUsers.AddAsync(Db, "member@example.test");
        var oldSession = (await Login(TestUsers.Password)).Headers.GetValues("Set-Cookie").Single(c => c.StartsWith(AuthCookie.Name)).Split(';')[0];

        var check = new HttpRequestMessage(HttpMethod.Get, "/api/auth/me");
        check.Headers.Add("Cookie", oldSession);
        Assert.Equal(HttpStatusCode.OK, (await Anonymous().SendAsync(check)).StatusCode); // the cookie really works

        Assert.Equal(HttpStatusCode.Accepted, (await Forgot("Member@Example.test")).StatusCode);
        var token = await TokenFromMailAsync("member@example.test", "reset-password");

        Assert.Equal(HttpStatusCode.OK, (await Reset(token)).StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await Login(TestUsers.Password)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Login(NewPassword)).StatusCode);
        var me = new HttpRequestMessage(HttpMethod.Get, "/api/auth/me");
        me.Headers.Add("Cookie", oldSession);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Anonymous().SendAsync(me)).StatusCode);
        Assert.Equal("RESET_TOKEN_INVALID", await Code(await Reset(token, "yet another password")));
    }

    [Fact]
    public async Task A_reset_says_how_many_connected_assistants_it_disconnected_and_that_the_calendar_feed_ended()
    {
        var member = await TestUsers.AddAsync(Db, "member@example.test");
        var db = NewContext();
        // One working, one expired but not swept yet, one approval whose code was never exchanged: only the first counts (#178).
        db.McpConnections.Add(new McpConnection { Id = Guid.NewGuid(), UserId = member.Id, ClientName = "Claude", RedirectHost = "claude.ai", ClientIdHash = "a", RefreshTokenHash = "r", RefreshExpiresAt = DateTimeOffset.UtcNow.AddDays(1), AccessTokenHash = "t", CreatedAt = DateTimeOffset.UtcNow });
        db.McpConnections.Add(new McpConnection { Id = Guid.NewGuid(), UserId = member.Id, ClientName = "Claude", RedirectHost = "claude.ai", ClientIdHash = "d", RefreshTokenHash = "old", RefreshExpiresAt = DateTimeOffset.UtcNow.AddDays(-1), CreatedAt = DateTimeOffset.UtcNow });
        db.McpConnections.Add(new McpConnection { Id = Guid.NewGuid(), UserId = member.Id, ClientName = "Claude", RedirectHost = "claude.ai", ClientIdHash = "b", CodeHash = "c", CreatedAt = DateTimeOffset.UtcNow });
        db.CalendarFeeds.Add(new CalendarFeed { UserId = member.Id, TokenHash = "f", CreatedAt = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();

        await Forgot("member@example.test");
        var reset = await Reset(await TokenFromMailAsync("member@example.test", "reset-password"));

        Assert.Equal("{\"disconnectedAssistants\":1,\"calendarFeedEnded\":true}", await reset.Content.ReadAsStringAsync());
        Assert.Equal((0, 0), (await NewContext().McpConnections.CountAsync(), await NewContext().CalendarFeeds.CountAsync()));
    }

    [Fact]
    public async Task A_reset_lifts_the_block_from_failed_logins()
    {
        await TestUsers.AddAsync(Db, "member@example.test");
        for (var i = 0; i < LoginThrottle.MaxFailures; i++)
            await Login("not the password");
        Assert.Equal("TOO_MANY_ATTEMPTS", await Code(await Login(TestUsers.Password)));

        await Forgot("member@example.test");
        Assert.Equal(HttpStatusCode.OK, (await Reset(await TokenFromMailAsync("member@example.test", "reset-password"))).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await Login(NewPassword)).StatusCode);
    }

    [Fact]
    public async Task Known_and_unknown_emails_take_at_least_the_same_time()
    {
        await TestUsers.AddAsync(Db, "member@example.test");
        foreach (var email in new[] { "nobody@example.test", "member@example.test" })
        {
            var started = System.Diagnostics.Stopwatch.GetTimestamp();
            Assert.Equal(HttpStatusCode.Accepted, (await Forgot(email)).StatusCode);
            Assert.True(System.Diagnostics.Stopwatch.GetElapsedTime(started) >= MarketingKanban.Api.Controllers.AuthController.ForgotPasswordMinimumTime);
        }
    }

    [Theory]
    [InlineData("nobody@example.test")]
    [InlineData("disabled@example.test")]
    public async Task Unknown_and_disabled_accounts_get_the_same_answer_and_no_mail(string email)
    {
        await TestUsers.AddAsync(Db, "disabled@example.test", disabled: true);

        var response = await Forgot(email);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Equal("", await response.Content.ReadAsStringAsync());
        Assert.False(await NewContext().EmailMessages.AnyAsync());
    }

    [Fact]
    public async Task An_expired_link_is_refused()
    {
        await TestUsers.AddAsync(Db, "member@example.test");
        await Forgot("member@example.test");
        var token = await TokenFromMailAsync("member@example.test", "reset-password");
        await Db.PasswordResetTokens.ExecuteUpdateAsync(s => s.SetProperty(t => t.ExpiresAt, DateTimeOffset.UtcNow.AddSeconds(-1)));

        Assert.Equal("RESET_TOKEN_INVALID", await Code(await Reset(token)));
        Assert.Equal(HttpStatusCode.OK, (await Login(TestUsers.Password)).StatusCode);
    }

    [Fact]
    public async Task Only_the_newest_link_works()
    {
        await TestUsers.AddAsync(Db, "member@example.test");
        await Forgot("member@example.test");
        var first = await TokenFromMailAsync("member@example.test", "reset-password");
        await Task.Delay(10);
        await Forgot("member@example.test");
        var second = await TokenFromMailAsync("member@example.test", "reset-password");

        Assert.Equal("RESET_TOKEN_INVALID", await Code(await Reset(first)));
        Assert.Equal(HttpStatusCode.OK, (await Reset(second)).StatusCode);
    }

    [Fact]
    public async Task Changing_the_password_in_the_app_ends_an_open_link()
    {
        await TestUsers.AddAsync(Db, "member@example.test");
        await TestUsers.AddAsync(Db, "other@example.test");
        await Forgot("member@example.test");
        await Forgot("other@example.test");
        var token = await TokenFromMailAsync("member@example.test", "reset-password");
        var session = (await Login(TestUsers.Password)).Headers.GetValues("Set-Cookie").Single(c => c.StartsWith(AuthCookie.Name)).Split(';')[0];
        async Task<HttpResponseMessage> Change(string current)
        {
            var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/change-password") { Content = JsonContent.Create(new { currentPassword = current, newPassword = NewPassword }) };
            request.Headers.Add("Cookie", session);
            return await Anonymous().SendAsync(request);
        }

        // Someone guessing at an unlocked computer doesn't take the owner's link away.
        Assert.Equal(HttpStatusCode.BadRequest, (await Change("not the password")).StatusCode);
        Assert.Equal(2, await NewContext().PasswordResetTokens.CountAsync(t => t.ExpiresAt > DateTimeOffset.UtcNow));

        Assert.Equal(HttpStatusCode.OK, (await Change(TestUsers.Password)).StatusCode);

        Assert.Equal("RESET_TOKEN_INVALID", await Code(await Reset(token, "the password of a thief")));
        Assert.Equal(HttpStatusCode.OK, (await Login(NewPassword)).StatusCode);
        // Only theirs: the other person's link still works, and so does a new one.
        Assert.Equal(HttpStatusCode.OK, (await Reset(await TokenFromMailAsync("other@example.test", "reset-password"))).StatusCode);
        await Forgot("member@example.test");
        Assert.Equal(HttpStatusCode.OK, (await Reset(await TokenFromMailAsync("member@example.test", "reset-password"), "yet another password")).StatusCode);
    }

    [Fact]
    public async Task A_link_that_is_being_used_while_the_password_changes_is_refused()
    {
        var user = await TestUsers.AddAsync(Db, "member@example.test");
        await Forgot("member@example.test");
        var token = await TokenFromMailAsync("member@example.test", "reset-password");
        var hash = (await NewContext().Users.SingleAsync()).PasswordHash;

        // The reset has looked the link up and wants to use it, while the change has the link and isn't done yet.
        var response = await WhileWaitingAsync(
            db => db.PasswordResetTokens.Where(t => t.UserId == user.Id).ExecuteUpdateAsync(s => s.SetProperty(t => t.CreatedAt, t => t.CreatedAt)),
            () => Reset(token, "the password of a thief"),
            db => PasswordResetService.EndOpenLinksAsync(db, user.Id, DateTimeOffset.UtcNow, default));

        Assert.Equal("RESET_TOKEN_INVALID", await Code(response));
        Assert.Equal(hash, (await NewContext().Users.SingleAsync()).PasswordHash);
    }

    [Fact]
    public async Task A_password_change_never_lands_on_top_of_a_link_that_was_used_first()
    {
        var user = await TestUsers.AddAsync(Db, "member@example.test");
        await Forgot("member@example.test");
        var session = (await Login(TestUsers.Password)).Headers.GetValues("Set-Cookie").Single(c => c.StartsWith(AuthCookie.Name)).Split(';')[0];
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/change-password") { Content = JsonContent.Create(new { currentPassword = TestUsers.Password, newPassword = NewPassword }) };
        request.Headers.Add("Cookie", session);

        // The link connects a Google account: the password is gone. Another one next to it would be a second way in.
        var response = await WhileWaitingAsync(
            db => db.PasswordResetTokens.Where(t => t.UserId == user.Id).ExecuteUpdateAsync(s => s.SetProperty(t => t.UsedAt, DateTimeOffset.UtcNow)),
            () => Anonymous().SendAsync(request),
            db => db.Users.Where(u => u.Id == user.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.PasswordHash, (string?)null)));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Null((await NewContext().Users.SingleAsync()).PasswordHash);
    }

    [Fact]
    public async Task At_most_three_mails_per_hour()
    {
        await TestUsers.AddAsync(Db, "member@example.test");

        for (var i = 0; i < PasswordResetService.MaxPerHour + 2; i++)
            Assert.Equal(HttpStatusCode.Accepted, (await Forgot("member@example.test")).StatusCode);

        Assert.Equal(PasswordResetService.MaxPerHour, await NewContext().EmailMessages.CountAsync());
    }

    [Fact]
    public async Task Email_link_endpoints_are_rate_limited_per_ip_apart_from_login()
    {
        await TestUsers.AddAsync(Db, "member@example.test");
        for (var i = 0; i < LoginRateLimit.PermitsPerMinute; i++)
            await Forgot("nobody@example.test");

        var limited = await Anonymous().PostAsJsonAsync("/api/invites/lookup", new { token = "x" });

        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.Equal("TOO_MANY_ATTEMPTS", await Code(limited));
        Assert.Equal(HttpStatusCode.OK, (await Login(TestUsers.Password)).StatusCode);
    }

    [Fact]
    public async Task A_link_used_twice_at_once_works_once()
    {
        await TestUsers.AddAsync(Db, "member@example.test");
        await Forgot("member@example.test");
        var token = await TokenFromMailAsync("member@example.test", "reset-password");

        var responses = await Task.WhenAll(Enumerable.Range(0, 5).Select(i => Reset(token, $"new password number {i}")));

        Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.OK));
        Assert.Equal(4, responses.Count(r => r.StatusCode == HttpStatusCode.BadRequest));
    }

    [Fact]
    public async Task A_short_new_password_is_refused_and_the_link_stays_usable()
    {
        await TestUsers.AddAsync(Db, "member@example.test");
        await Forgot("member@example.test");
        var token = await TokenFromMailAsync("member@example.test", "reset-password");

        var response = await Reset(token, "short");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Reset(token)).StatusCode);
    }
}
