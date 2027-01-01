using System.Net;
using System.Net.Http.Json;
using MarketingKanban.Api.Authorization;
using MarketingKanban.Tests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace MarketingKanban.Tests.Auth;

/// <summary>
/// The cookie says which session it is; how long that one lasts is counted on the server. Tabs share the cookie, so the
/// answer to a request with an old session may never put that one back over the one from a new password (#279).
/// </summary>
[Collection(DatabaseCollection.Name)]
public class SessionCookieTests(PostgresFixture fixture) : DatabaseTestBase(fixture)
{
    private sealed class Factory(string cs, TimeProvider time) : ApiFactory(cs)
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureServices(services => services.AddSingleton(time));
        }
    }

    private readonly FakeTimeProvider _time = new(DateTimeOffset.UtcNow);
    private HttpClient? _client;
    private HttpClient Client => _client ??= CreateApi(cs => new Factory(cs, _time))
        .CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), HandleCookies = false });

    private async Task<string> LoginAsync()
    {
        await TestUsers.AddAsync(Db, "ann@example.test");
        return Cookie(await Client.PostAsJsonAsync("/api/auth/login", new { email = "ann@example.test", password = TestUsers.Password }))!;
    }

    /// <summary>The session cookie this answer sets, with its attributes; null when it leaves the cookie alone.</summary>
    private static string? Cookie(HttpResponseMessage r) =>
        r.Headers.TryGetValues("Set-Cookie", out var all) ? all.SingleOrDefault(c => c.StartsWith(AuthCookie.Name + "=")) : null;

    private Task<HttpResponseMessage> Send(HttpMethod method, string url, string cookie, object? body = null)
    {
        var request = new HttpRequestMessage(method, url) { Content = body is null ? null : JsonContent.Create(body) };
        request.Headers.Add("Cookie", cookie.Split(';')[0]);
        return Client.SendAsync(request);
    }

    /// <summary>Time passes for someone who uses the app every day.</summary>
    private async Task UseForAsync(int days)
    {
        _time.Advance(TimeSpan.FromDays(days));
        await NewContext().UserSessions.ExecuteUpdateAsync(s => s.SetProperty(x => x.LastSeenAt, _time.GetUtcNow()));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(8)]
    [InlineData(300)]
    public async Task A_late_request_with_the_old_session_leaves_the_new_cookie_alone(int days)
    {
        var old = await LoginAsync();
        await UseForAsync(days);
        var changed = await Send(HttpMethod.Post, "/api/auth/change-password", old, new { currentPassword = TestUsers.Password, newPassword = "a brand new passphrase" });
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);

        foreach (var url in new[] { "/api/boards", "/api/auth/me" })
        {
            var late = await Send(HttpMethod.Get, url, old);
            Assert.Equal(HttpStatusCode.Unauthorized, late.StatusCode);
            Assert.Null(Cookie(late));
        }
        Assert.Equal(HttpStatusCode.OK, (await Send(HttpMethod.Get, "/api/boards", Cookie(changed)!)).StatusCode);
    }

    /// <summary>Such as an upload from before the change that is done after it: its answer comes after the new cookie.</summary>
    [Theory]
    [InlineData(8)]
    [InlineData(300)]
    public async Task An_ordinary_answer_never_sets_the_cookie(int days)
    {
        var cookie = await LoginAsync();
        await UseForAsync(days);

        var answer = await Send(HttpMethod.Get, "/api/boards", cookie);
        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        Assert.Null(Cookie(answer));
    }

    [Fact]
    public async Task Opening_the_app_gives_the_cookie_a_new_date_in_time()
    {
        var cookie = await LoginAsync();
        Assert.Null(Cookie(await Send(HttpMethod.Get, "/api/auth/me", cookie))); // still new

        await UseForAsync(200);
        var renewed = Cookie(await Send(HttpMethod.Get, "/api/auth/me", cookie));
        Assert.NotNull(renewed);
        Assert.Contains("expires=", renewed);

        await UseForAsync(300); // the first one would be over by now
        Assert.Equal(HttpStatusCode.Unauthorized, (await Send(HttpMethod.Get, "/api/boards", cookie)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Send(HttpMethod.Get, "/api/boards", renewed)).StatusCode);
        Assert.Equal(1, await NewContext().UserSessions.CountAsync()); // the same session
    }
}
