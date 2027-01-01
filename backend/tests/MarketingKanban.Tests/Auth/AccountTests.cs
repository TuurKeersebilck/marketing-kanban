using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MarketingKanban.Api.Authorization;
using MarketingKanban.Domain.Entities;
using MarketingKanban.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;

namespace MarketingKanban.Tests.Auth;

/// <summary>
/// Settings → Account (#87) with the real cookie: test auth never reads cookies, so "every session ends
/// and this device gets a new one" would pass vacuously with it.
/// </summary>
[Collection(DatabaseCollection.Name)]
public class AccountTests(PostgresFixture fixture) : DatabaseTestBase(fixture)
{
    private static readonly WebApplicationFactoryClientOptions Https = new() { BaseAddress = new Uri("https://localhost"), HandleCookies = false };
    private const string NewPassword = "a brand new passphrase";

    private HttpClient? _client;
    private HttpClient Client => _client ??= CreateApi().CreateClient(Https);

    private async Task<string> LoginAsync(string email = "ann@example.test", string password = TestUsers.Password)
    {
        var r = await Client.PostAsJsonAsync("/api/auth/login", new { email, password });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return NewCookie(r);
    }

    private static string NewCookie(HttpResponseMessage r) =>
        r.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith(AuthCookie.Name + "=")).Split(';')[0];

    private Task<HttpResponseMessage> Send(HttpMethod method, string url, string cookie, object? body = null)
    {
        var request = new HttpRequestMessage(method, url) { Content = body is null ? null : JsonContent.Create(body) };
        request.Headers.Add("Cookie", cookie);
        return Client.SendAsync(request);
    }

    private Task<HttpResponseMessage> ChangePassword(string cookie, string current, string next) =>
        Send(HttpMethod.Post, "/api/auth/change-password", cookie, new { currentPassword = current, newPassword = next });

    private static async Task<JsonElement> Json(HttpResponseMessage r) =>
        JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement;

    private static async Task AssertFieldError(HttpResponseMessage r, string field)
    {
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.True((await Json(r)).GetProperty("errors").TryGetProperty(field, out _), $"no error for {field}");
    }

    [Fact]
    public async Task Changing_the_name_returns_the_new_profile()
    {
        await TestUsers.AddAsync(Db, "ann@example.test");
        var cookie = await LoginAsync();

        var r = await Send(HttpMethod.Put, "/api/auth/me", cookie, new { displayName = "  Ann Peeters " });

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal("Ann Peeters", (await Json(r)).GetProperty("displayName").GetString());
        Assert.Equal("Ann Peeters", NewContext().Users.Single().DisplayName);
    }

    [Theory]
    [InlineData("   ")]
    [InlineData("x", 101)]
    public async Task A_name_must_be_1_to_100_characters(string name, int repeat = 1)
    {
        await TestUsers.AddAsync(Db, "ann@example.test");
        var before = NewContext().Users.Single().DisplayName;

        await AssertFieldError(await Send(HttpMethod.Put, "/api/auth/me", await LoginAsync(),
            new { displayName = string.Concat(Enumerable.Repeat(name, repeat)) }), "displayName");
        Assert.Equal(before, NewContext().Users.Single().DisplayName);
    }

    [Fact]
    public async Task New_password_works_and_every_session_ends_but_this_device_gets_a_new_one()
    {
        await TestUsers.AddAsync(Db, "ann@example.test");
        var laptop = await LoginAsync();
        var phone = await LoginAsync();

        var changed = await ChangePassword(laptop, TestUsers.Password, NewPassword);
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        // It outlives closing the browser, like the one from signing in.
        Assert.Contains("expires=", changed.Headers.GetValues("Set-Cookie").Single(), StringComparison.OrdinalIgnoreCase);

        Assert.Equal(HttpStatusCode.OK, (await Send(HttpMethod.Get, "/api/auth/me", NewCookie(changed))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Send(HttpMethod.Get, "/api/auth/me", laptop)).StatusCode); // a copy of it (#279)
        Assert.Equal(HttpStatusCode.Unauthorized, (await Send(HttpMethod.Get, "/api/auth/me", phone)).StatusCode);
        Assert.Equal(1, await NewContext().UserSessions.CountAsync());
        var old = await Client.PostAsJsonAsync("/api/auth/login", new { email = "ann@example.test", password = TestUsers.Password });
        Assert.Equal(HttpStatusCode.Unauthorized, old.StatusCode);
        await LoginAsync(password: NewPassword);
    }

    /// <summary>Another tab can have a request on its way: its answer comes after the new cookie, and must not remove that (#279).</summary>
    [Fact]
    public async Task A_late_request_with_the_old_session_leaves_the_new_cookie_alone()
    {
        await TestUsers.AddAsync(Db, "ann@example.test");
        var old = await LoginAsync();
        await ChangePassword(old, TestUsers.Password, NewPassword);

        var late = await Send(HttpMethod.Get, "/api/boards", old);
        Assert.Equal(HttpStatusCode.Unauthorized, late.StatusCode);
        Assert.False(late.Headers.Contains("Set-Cookie"));
    }

    [Fact]
    public async Task A_wrong_current_password_is_a_field_error_not_a_sign_out()
    {
        await TestUsers.AddAsync(Db, "ann@example.test");
        var cookie = await LoginAsync();
        var hash = NewContext().Users.Single().PasswordHash;

        // 400, not 401: the app treats 401 as "signed out" and would end the session.
        await AssertFieldError(await ChangePassword(cookie, "not my password", NewPassword), "currentPassword");

        Assert.Equal(hash, NewContext().Users.Single().PasswordHash);
        Assert.Equal(HttpStatusCode.OK, (await Send(HttpMethod.Get, "/api/auth/me", cookie)).StatusCode);
    }

    [Fact]
    public async Task A_too_short_new_password_is_refused()
    {
        await TestUsers.AddAsync(Db, "ann@example.test");
        var hash = NewContext().Users.Single().PasswordHash;

        await AssertFieldError(await ChangePassword(await LoginAsync(), TestUsers.Password, "short"), "newPassword");
        Assert.Equal(hash, NewContext().Users.Single().PasswordHash);
    }

    [Fact]
    public async Task Guessing_the_current_password_locks_like_signing_in()
    {
        await TestUsers.AddAsync(Db, "ann@example.test");
        var cookie = await LoginAsync();
        for (var i = 0; i < 5; i++)
            await ChangePassword(cookie, $"guess number {i}", NewPassword);

        var r = await ChangePassword(cookie, TestUsers.Password, NewPassword);

        Assert.Equal(HttpStatusCode.TooManyRequests, r.StatusCode);
        Assert.Equal("TOO_MANY_ATTEMPTS", (await Json(r)).GetProperty("code").GetString());
        // A separate counter: the owner can still sign in on another device.
        await LoginAsync();
    }

    [Fact]
    public async Task Signed_out_is_401()
    {
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await Client.PutAsJsonAsync("/api/auth/me", new { displayName = "X" })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await Client.PostAsJsonAsync("/api/auth/change-password", new { currentPassword = "x", newPassword = NewPassword })).StatusCode);
    }
}
