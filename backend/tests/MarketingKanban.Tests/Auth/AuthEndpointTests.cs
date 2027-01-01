using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MarketingKanban.Api.Authorization;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;
using MarketingKanban.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;

namespace MarketingKanban.Tests.Auth;

/// <summary>Login, session and logout through the real pipeline with the real cookie.</summary>
[Collection(DatabaseCollection.Name)]
public class AuthEndpointTests(PostgresFixture fixture) : DatabaseTestBase(fixture)
{
    // HTTPS, or the client would refuse to send the Secure __Host- cookie back.
    private static readonly WebApplicationFactoryClientOptions Https = new() { BaseAddress = new Uri("https://localhost"), HandleCookies = false };

    private HttpClient Client() => CreateApi().CreateClient(Https);

    private static Task<HttpResponseMessage> Login(HttpClient client, string email, string password = TestUsers.Password) =>
        client.PostAsJsonAsync("/api/auth/login", new { email, password });

    private static string CookieOf(HttpResponseMessage response) =>
        response.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith(AuthCookie.Name + "="));

    /// <summary>A request carrying the cookie the way a browser would (name=value only).</summary>
    private static HttpRequestMessage With(HttpMethod method, string url, string setCookie)
    {
        var request = new HttpRequestMessage(method, url);
        request.Headers.Add("Cookie", setCookie.Split(';')[0]);
        return request;
    }

    private static async Task<JsonElement> Json(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;

    [Fact]
    public async Task Login_sets_a_locked_down_cookie_and_returns_the_profile()
    {
        await TestUsers.AddAsync(Db, "admin@example.test", WorkspaceRole.Admin);
        var client = Client();

        var response = await Login(client, "Admin@Example.test ");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var cookie = CookieOf(response).ToLowerInvariant();
        Assert.Contains("httponly", cookie);
        Assert.Contains("secure", cookie);
        Assert.Contains("samesite=strict", cookie);
        Assert.Contains("path=/", cookie);
        Assert.DoesNotContain("domain=", cookie);
        // Persistent, so closing the browser doesn't sign out: a year ahead. The server ends an unused session after 14 days itself.
        var expires = DateTimeOffset.Parse(cookie.Split("expires=")[1].Split(';')[0]);
        Assert.InRange(expires, DateTimeOffset.UtcNow.AddDays(364), DateTimeOffset.UtcNow.AddDays(366));

        var body = await Json(response);
        Assert.Equal("admin@example.test", body.GetProperty("email").GetString());
        Assert.Equal("Admin", body.GetProperty("workspaceRole").GetString());
        Assert.Contains("BoardCreate", body.GetProperty("workspacePermissions").EnumerateArray().Select(p => p.GetString()));
        // The token never reaches JS: nothing in the body looks like it.
        Assert.DoesNotContain(CookieOf(response).Split(';')[0].Split('=', 2)[1], await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task The_cookie_signs_later_requests_in()
    {
        await TestUsers.AddAsync(Db, "member@example.test");
        var client = Client();
        var cookie = CookieOf(await Login(client, "member@example.test"));

        var me = await client.SendAsync(With(HttpMethod.Get, "/api/auth/me", cookie));

        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
        var body = await Json(me);
        Assert.Equal("Member", body.GetProperty("workspaceRole").GetString());
        Assert.Empty(body.GetProperty("workspacePermissions").EnumerateArray());
        Assert.Equal(Workspace.DefaultTimeZone, body.GetProperty("workspaceTimeZone").GetString());
    }

    [Fact]
    public async Task Me_without_a_cookie_is_401_with_the_error_shape()
    {
        var response = await Client().GetAsync("/api/auth/me");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("UNAUTHORIZED", (await Json(response)).GetProperty("code").GetString());
    }

    [Theory]
    [InlineData("member@example.test", "wrong password!!")]
    [InlineData("nobody@example.test", TestUsers.Password)]
    [InlineData("disabled@example.test", TestUsers.Password)]
    public async Task Failed_logins_all_look_the_same(string email, string password)
    {
        await TestUsers.AddAsync(Db, "member@example.test");
        await TestUsers.AddAsync(Db, "disabled@example.test", disabled: true);

        var response = await Login(Client(), email, password);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.False(response.Headers.Contains("Set-Cookie"));
        var body = await Json(response);
        Assert.Equal("INVALID_CREDENTIALS", body.GetProperty("code").GetString());
        Assert.Equal("Email or password is incorrect.", body.GetProperty("message").GetString());
    }

    [Fact]
    public async Task Logout_ends_the_session_even_for_a_copied_cookie()
    {
        await TestUsers.AddAsync(Db, "member@example.test");
        var client = Client();
        var cookie = CookieOf(await Login(client, "member@example.test"));

        var logout = await client.SendAsync(With(HttpMethod.Post, "/api/auth/logout", cookie));
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        Assert.Contains("expires=thu, 01 jan 1970", CookieOf(logout).ToLowerInvariant());

        var replay = await client.SendAsync(With(HttpMethod.Get, "/api/auth/me", cookie));
        Assert.Equal(HttpStatusCode.Unauthorized, replay.StatusCode);
        Assert.False(await NewContext().UserSessions.AnyAsync());
    }

    [Fact]
    public async Task Logout_without_a_session_is_fine()
    {
        var response = await Client().PostAsync("/api/auth/logout", null);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    [Fact]
    public async Task Logout_ends_only_that_session()
    {
        await TestUsers.AddAsync(Db, "member@example.test");
        var client = Client();
        var phone = CookieOf(await Login(client, "member@example.test"));
        var laptop = CookieOf(await Login(client, "member@example.test"));

        await client.SendAsync(With(HttpMethod.Post, "/api/auth/logout", phone));

        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(With(HttpMethod.Get, "/api/auth/me", laptop))).StatusCode);
    }

    [Fact]
    public async Task Disabling_a_user_ends_their_session_at_once()
    {
        var user = await TestUsers.AddAsync(Db, "member@example.test");
        var client = Client();
        var cookie = CookieOf(await Login(client, "member@example.test"));

        await Db.Users.Where(u => u.Id == user.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.IsDisabled, true));

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(With(HttpMethod.Get, "/api/auth/me", cookie))).StatusCode);
    }

    [Fact]
    public async Task An_idle_session_expires_on_the_server_too()
    {
        await TestUsers.AddAsync(Db, "member@example.test");
        var client = Client();
        var cookie = CookieOf(await Login(client, "member@example.test"));

        await Db.UserSessions.ExecuteUpdateAsync(s => s.SetProperty(x => x.LastSeenAt, DateTimeOffset.UtcNow.AddDays(-15)));

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(With(HttpMethod.Get, "/api/auth/me", cookie))).StatusCode);
    }

    [Fact]
    public async Task Too_many_failures_for_one_email_block_it_even_with_the_right_password()
    {
        await TestUsers.AddAsync(Db, "member@example.test");
        var client = Client();
        for (var i = 0; i < 5; i++)
            Assert.Equal(HttpStatusCode.Unauthorized, (await Login(client, "member@example.test", "wrong password!!")).StatusCode);

        var response = await Login(client, "member@example.test");

        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        Assert.Equal("TOO_MANY_ATTEMPTS", (await Json(response)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task One_ip_is_limited_across_emails()
    {
        var client = Client();
        for (var i = 0; i < LoginRateLimit.PermitsPerMinute; i++)
            await Login(client, $"user{i}@example.test");

        var response = await Login(client, "another@example.test");

        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        Assert.Equal("TOO_MANY_ATTEMPTS", (await Json(response)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Invalid_input_is_a_validation_error()
    {
        var response = await Client().PostAsJsonAsync("/api/auth/login", new { email = "not-an-email", password = "" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var errors = (await Json(response)).GetProperty("errors");
        Assert.True(errors.TryGetProperty("email", out _));
        Assert.True(errors.TryGetProperty("password", out _));
    }
}
