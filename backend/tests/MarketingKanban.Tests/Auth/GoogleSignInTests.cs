using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Web;
using MarketingKanban.Api.Authorization;
using MarketingKanban.Application.Auth;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;
using MarketingKanban.Tests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;

namespace MarketingKanban.Tests.Auth;

/// <summary>Sign in with Google (#200), over HTTP with the real cookies and the real OpenID Connect handler.</summary>
public abstract class GoogleTestBase(PostgresFixture fixture) : DatabaseTestBase(fixture)
{
    protected static readonly FakeGoogle.Person Ann = new("google-ann", "ann@example.test");

    private const string Inviter = "inviter@example.test";
    private User? _inviter;

    /// <summary>Everyone except the admin who sent the invites, read fresh.</summary>
    protected IQueryable<User> People() => NewContext().Users.Where(u => u.Email != Inviter);

    protected FakeGoogle Google { get; } = new();
    private GoogleApiFactory? _api;
    protected GoogleApiFactory Api => _api ??= CreateApi(cs => new GoogleApiFactory(cs, Google));

    protected GoogleBrowser Browser() => new(Api.CreateClient(new WebApplicationFactoryClientOptions
        { BaseAddress = new Uri("https://localhost"), HandleCookies = false, AllowAutoRedirect = false }), Google);

    /// <summary>An existing account, as from the time of passwords or already connected.</summary>
    protected async Task<User> AddUserAsync(string email, string? subject = null, bool disabled = false, WorkspaceRole role = WorkspaceRole.Member)
    {
        var user = await TestUsers.AddAsync(Db, email, role, disabled);
        if (subject is not null)
        {
            user.PasswordHash = null;
            Db.UserLogins.Add(new IdentityUserLogin<Guid> { LoginProvider = "Google", ProviderKey = subject, UserId = user.Id });
            await Db.SaveChangesAsync();
        }
        return user;
    }

    protected async Task<string> AddInviteAsync(string email, Guid? boardId = null, BoardRole? role = null, TimeSpan? lifetime = null)
    {
        _inviter ??= await AddUserAsync(Inviter, "google-inviter", role: WorkspaceRole.Admin);
        var token = SecureTokens.Create();
        Db.Invites.Add(new Invite
        {
            Id = Guid.NewGuid(), Email = email, NormalizedEmail = PasswordRules.Normalize(email), Boards = boardId is { } b ? [new InviteBoard { BoardId = b, Role = role!.Value }] : [],
            InvitedByUserId = _inviter.Id, TokenHash = SecureTokens.Hash(token), CreatedAt = DateTimeOffset.UtcNow,
            ExpiresAt = DateTimeOffset.UtcNow + (lifetime ?? TimeSpan.FromDays(7)),
        });
        await Db.SaveChangesAsync();
        return token;
    }

    protected async Task<string> TokenFromMailAsync(string to, string path)
    {
        var mail = await NewContext().EmailMessages.Where(m => m.To == to).OrderByDescending(m => m.CreatedAt).FirstAsync();
        var match = Regex.Match(mail.TextBody, $@"/{path}#([A-Za-z0-9_-]+)");
        Assert.True(match.Success, $"No /{path}# link in: {mail.TextBody}");
        return match.Groups[1].Value;
    }

    protected async Task<string> ConnectTokenAsync(GoogleBrowser browser, string email)
    {
        Assert.Equal(HttpStatusCode.Accepted, (await browser.SendAsync(HttpMethod.Post, "/api/auth/connect-link", new { email })).StatusCode);
        return await TokenFromMailAsync(email, "connect-account");
    }

    protected static async Task<string?> Code(HttpResponseMessage r) =>
        JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.GetProperty("code").GetString();

    protected static async Task AssertSignedInAsync(GoogleBrowser browser, string email)
    {
        var me = await browser.MeAsync();
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
        Assert.Equal(email, JsonDocument.Parse(await me.Content.ReadAsStringAsync()).RootElement.GetProperty("email").GetString());
    }

    protected async Task AssertRefusedAsync(GoogleBrowser browser, string expected, string actual)
    {
        Assert.Equal(expected, actual);
        Assert.DoesNotContain(AuthCookie.Name, browser.Cookies.Keys);
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.MeAsync()).StatusCode);
    }
}

[Collection(DatabaseCollection.Name)]
public class GoogleLoginTests(PostgresFixture fixture) : GoogleTestBase(fixture)
{
    [Fact]
    public async Task A_connected_account_signs_in_and_continues_where_it_was_going()
    {
        await AddUserAsync("ann@example.test", Ann.Subject);
        var browser = Browser();

        Assert.Equal("/connect?client_id=abc&state=x%20y", await browser.GoAsync("Login", Ann, returnTo: "/connect?client_id=abc&state=x%20y"));

        await AssertSignedInAsync(browser, "ann@example.test");
        var session = browser.SetCookies.Single(c => c.StartsWith(AuthCookie.Name, StringComparison.Ordinal)).ToLowerInvariant();
        Assert.Contains("httponly", session);
        Assert.Contains("secure", session);
        Assert.Contains("samesite=strict", session);
        Assert.Single(browser.Cookies); // the two cookies of the trip are gone
    }

    [Fact]
    public async Task The_trip_asks_Google_for_the_minimum_and_uses_our_own_address()
    {
        var browser = Browser();
        var q = HttpUtility.ParseQueryString(new Uri(await browser.StartUrlAsync("Login")).Query);

        Assert.Equal("https://kanban.example.test/api/auth/google/callback", q["redirect_uri"]); // APP_URL, not the request's host
        Assert.Equal("code", q["response_type"]);
        Assert.Equal("openid email profile", q["scope"]);
        Assert.Equal("S256", q["code_challenge_method"]);
        Assert.False(string.IsNullOrEmpty(q["nonce"]));
        Assert.Null(q["prompt"]);
        Assert.All(browser.SetCookies, c =>
        {
            Assert.Contains("httponly", c, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("secure", c, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("samesite=lax", c, StringComparison.OrdinalIgnoreCase);
            Assert.StartsWith("__Host-mk-google-", c);
            Assert.Contains("path=/;", c, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("domain=", c, StringComparison.OrdinalIgnoreCase);
        });

        var again = HttpUtility.ParseQueryString(new Uri(await browser.StartUrlAsync("Login", chooseAccount: true)).Query);
        Assert.Equal("select_account", again["prompt"]);
    }

    [Fact]
    public async Task The_subject_decides_never_the_email()
    {
        await AddUserAsync("ann@example.test", Ann.Subject);

        // Ann changed her address at Google: still Ann.
        var ann = Browser();
        Assert.Equal("/", await ann.GoAsync("Login", Ann with { Email = "ann.new@example.test" }));
        await AssertSignedInAsync(ann, "ann@example.test");

        // Someone else got Ann's old address: not Ann.
        var other = Browser();
        await AssertRefusedAsync(other, "/login?error=GOOGLE_NOT_CONNECTED", await other.GoAsync("Login", Ann with { Subject = "someone-else" }));
    }

    [Fact]
    public async Task Nobody_gets_in_without_an_invite_and_no_account_is_created()
    {
        var browser = Browser();
        await AssertRefusedAsync(browser, "/login?error=GOOGLE_NO_ACCESS", await browser.GoAsync("Login", Ann));
        Assert.Equal(0, await NewContext().Users.CountAsync());
        Assert.Equal(0, await NewContext().UserLogins.CountAsync());
    }

    [Fact]
    public async Task An_open_invite_needs_its_link_and_an_expired_one_says_nothing()
    {
        await AddInviteAsync("ann@example.test");
        await AddInviteAsync("bob@example.test", lifetime: TimeSpan.FromMinutes(-1));

        var ann = Browser();
        await AssertRefusedAsync(ann, "/login?error=INVITE_LINK_NEEDED", await ann.GoAsync("Login", Ann));
        var bob = Browser();
        await AssertRefusedAsync(bob, "/login?error=GOOGLE_NO_ACCESS", await bob.GoAsync("Login", new("google-bob", "bob@example.test")));
        // An address Google didn't verify learns nothing about ours.
        var unverified = Browser();
        await AssertRefusedAsync(unverified, "/login?error=GOOGLE_NO_ACCESS", await unverified.GoAsync("Login", Ann with { EmailVerified = false }));
        Assert.Equal(0, await People().CountAsync());
    }

    [Fact]
    public async Task A_disabled_user_is_refused()
    {
        await AddUserAsync("ann@example.test", Ann.Subject, disabled: true);
        var browser = Browser();
        await AssertRefusedAsync(browser, "/login?error=GOOGLE_NO_ACCESS", await browser.GoAsync("Login", Ann));
    }

    [Theory]
    [InlineData("//evil.example/x")]
    [InlineData("https://evil.example/x")]
    [InlineData("/\\evil.example")]
    [InlineData("/\t/evil.example")]
    [InlineData("@evil.example")]
    [InlineData(".evil.example")]
    public async Task A_return_address_never_leaves_the_app(string returnTo)
    {
        await AddUserAsync("ann@example.test", Ann.Subject);
        // CallbackAsync asserts the address starts with our own origin and a slash.
        var path = await Browser().GoAsync("Login", Ann, returnTo: returnTo);
        Assert.Equal("kanban.example.test", new Uri("https://kanban.example.test" + path).Host);
    }

    [Fact]
    public async Task The_address_of_the_assistant_approval_page_fits()
    {
        await AddUserAsync("ann@example.test", Ann.Subject);
        var returnTo = "/connect?client_id=" + new string('a', 3900);
        var browser = Browser();
        var (code, state) = Google.Approve(await browser.StartUrlAsync("Login", returnTo: returnTo), Ann);
        var query = $"?code={code}&state={Uri.EscapeDataString(state)}";
        Assert.InRange(query.Length, 1, 7500); // nginx refuses a request line over 8 KB
        Assert.Equal(returnTo, await browser.CallbackAsync(query));
    }

    [Fact]
    public async Task A_longer_address_never_stops_someone_from_signing_in()
    {
        await AddUserAsync("ann@example.test", Ann.Subject);
        Assert.Equal("/", await Browser().GoAsync("Login", Ann, returnTo: "/connect?client_id=" + new string('a', 4000)));
    }

    [Fact]
    public async Task Unfinished_trips_do_not_pile_up_cookies()
    {
        await AddUserAsync("ann@example.test", Ann.Subject);
        var browser = Browser();
        for (var i = 0; i < 12; i++)
        {
            await browser.StartUrlAsync("Login");
            Assert.InRange(browser.Cookies.Count, 2, 8);
        }
        Assert.Equal("/", await browser.GoAsync("Login", Ann));
    }

    [Fact]
    public async Task Cancelling_at_Google_returns_to_the_sign_in_page_and_remembers_the_destination()
    {
        var browser = Browser();
        var state = HttpUtility.ParseQueryString(new Uri(await browser.StartUrlAsync("Login", returnTo: "/b/MKT?due=week")).Query)["state"]!;
        await AssertRefusedAsync(browser, "/login?error=GOOGLE_CANCELLED&redirect=%2Fb%2FMKT%3Fdue%3Dweek",
            await browser.CallbackAsync($"?error=access_denied&state={Uri.EscapeDataString(state)}"));
    }
}

/// <summary>What an attacker, or a Google that isn't Google, could send.</summary>
[Collection(DatabaseCollection.Name)]
public class GoogleAttackTests(PostgresFixture fixture) : GoogleTestBase(fixture)
{
    private const string Failed = "/login?error=GOOGLE_FAILED";

    [Theory]
    [InlineData("nonce")]
    [InlineData("audience")]
    [InlineData("issuer")]
    [InlineData("signature")]
    [InlineData("expired")]
    [InlineData("down")]
    public async Task A_token_that_is_not_valid_for_this_trip_is_refused(string what)
    {
        await AddUserAsync("ann@example.test", Ann.Subject);
        switch (what)
        {
            case "nonce": Google.NonceOverride = "another-trip"; break;
            case "audience": Google.AudienceOverride = "another-app"; break;
            case "issuer": Google.IssuerOverride = "https://evil.example"; break;
            case "signature": Google.SigningKeyOverride = new RsaSecurityKey(RSA.Create(2048)) { KeyId = "google-1" }; break;
            case "expired": Google.Expires = DateTime.UtcNow.AddHours(-1); break;
            case "down": Google.Down = true; break;
        }
        var browser = Browser();
        await AssertRefusedAsync(browser, Failed, await browser.GoAsync("Login", Ann));
        Assert.Equal(1, Google.TokenRequests); // refused for the token, not before it
    }

    [Fact]
    public async Task A_missing_or_changed_state_is_refused_before_Google_is_asked()
    {
        await AddUserAsync("ann@example.test", Ann.Subject);
        var browser = Browser();
        var (code, state) = Google.Approve(await browser.StartUrlAsync("Login"), Ann);

        await AssertRefusedAsync(browser, Failed, await browser.CallbackAsync($"?code={code}"));
        await AssertRefusedAsync(browser, Failed, await browser.CallbackAsync($"?code={code}&state={state[..^5]}AAAAA"));
        await AssertRefusedAsync(browser, Failed, await browser.CallbackAsync(""));
        Assert.Equal(0, Google.TokenRequests);
    }

    [Fact]
    public async Task Someone_elses_callback_link_does_not_sign_you_in_as_them()
    {
        await AddUserAsync("ann@example.test", Ann.Subject);
        var (code, state) = Google.Approve(await Browser().StartUrlAsync("Login"), Ann);

        // The victim never started this trip, so their browser lacks its cookie.
        var victim = Browser();
        await AssertRefusedAsync(victim, Failed, await victim.CallbackAsync($"?code={code}&state={Uri.EscapeDataString(state)}"));
        // Also not when they started one of their own.
        await victim.StartUrlAsync("Login");
        await AssertRefusedAsync(victim, Failed, await victim.CallbackAsync($"?code={code}&state={Uri.EscapeDataString(state)}"));
        Assert.Equal(0, Google.TokenRequests);
    }

    [Fact]
    public async Task A_password_chosen_while_someone_signs_in_with_Google_keeps_them_out()
    {
        var ann = await AddUserAsync("ann@example.test", "google-ann");
        var change = NewContext();
        await using var tx = await change.Database.BeginTransactionAsync();
        await AccessDuringChangeTests.ChangeAsync(change, ann);
        var browser = Browser();
        var signingIn = browser.GoAsync("Login", Ann); // still connected when it is looked up
        await WaitingForLockAsync();
        await tx.CommitAsync();
        await AssertRefusedAsync(browser, "/login?error=GOOGLE_NOT_CONNECTED", await signingIn);
        Assert.Equal(0, await NewContext().UserSessions.CountAsync());
    }

    [Fact]
    public async Task Someone_disabled_while_signing_in_is_told_they_have_no_access()
    {
        var ann = await AddUserAsync("ann@example.test", "google-ann");
        var disabling = NewContext();
        await using var tx = await disabling.Database.BeginTransactionAsync();
        await disabling.Users.Where(u => u.Id == ann.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.IsDisabled, true));
        var browser = Browser();
        var signingIn = browser.GoAsync("Login", Ann);
        await WaitingForLockAsync();
        await tx.CommitAsync();
        await AssertRefusedAsync(browser, "/login?error=GOOGLE_NO_ACCESS", await signingIn);
    }

    [Fact]
    public async Task A_callback_works_once()
    {
        await AddUserAsync("ann@example.test", Ann.Subject);
        var browser = Browser();
        var (code, state) = Google.Approve(await browser.StartUrlAsync("Login"), Ann);
        var query = $"?code={code}&state={Uri.EscapeDataString(state)}";
        Assert.Equal("/", await browser.CallbackAsync(query));
        Assert.Equal(Failed, await browser.CallbackAsync(query));
        Assert.Equal(1, await NewContext().UserSessions.CountAsync());
    }

    [Theory]
    [InlineData("Invite")]
    [InlineData("Connect")]
    public async Task A_callback_address_from_a_log_never_gives_back_the_links_token(string flow)
    {
        await AddUserAsync("ann@example.test");
        var token = flow == "Invite" ? await AddInviteAsync("bob@example.test") : await ConnectTokenAsync(Browser(), "ann@example.test");
        var browser = Browser();
        var (code, state) = Google.Approve(await browser.StartUrlAsync(flow, token), Ann);
        var query = $"?code={code}&state={Uri.EscapeDataString(state)}";

        Assert.Equal("/login?error=GOOGLE_LINK_RETRY", await Browser().CallbackAsync(query)); // another browser
        Google.Down = true;
        Assert.Equal("/login?error=GOOGLE_LINK_RETRY", await browser.CallbackAsync(query)); // the same one, Google fails
    }

    [Fact]
    public async Task Repeating_the_way_back_is_limited_before_Google_is_asked()
    {
        var browser = Browser();
        var state = Uri.EscapeDataString(Google.Approve(await browser.StartUrlAsync("Login"), Ann).State);
        var kept = string.Join("; ", browser.Cookies.Select(c => $"{c.Key}={c.Value}"));
        var client = Api.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), HandleCookies = false, AllowAutoRedirect = false });
        client.DefaultRequestHeaders.Add("Cookie", kept); // an attacker who ignores that the cookie is used up
        const int limit = MarketingKanban.Api.Middleware.GoogleCallbackLimitMiddleware.PermitsPerMinute;
        string last = "";
        for (var i = 0; i < limit + 5; i++)
            last = (await client.GetAsync($"{GoogleSignIn.CallbackPath}?code=junk&state={state}")).Headers.Location!.OriginalString;
        Assert.EndsWith("/login?error=TOO_MANY_ATTEMPTS", last);
        Assert.Equal(limit, Google.TokenRequests);
    }

    [Fact]
    public async Task Another_site_cannot_start_it()
    {
        var client = Api.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        client.DefaultRequestHeaders.Remove("X-Requested-With");
        var response = await client.PostAsJsonAsync("/api/auth/google", new { flow = "Login" });
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("CSRF_CHECK_FAILED", await Code(response));
    }

    [Fact]
    public async Task The_token_of_an_emailed_link_is_not_readable_in_Googles_address()
    {
        var token = await AddInviteAsync("ann@example.test");
        var url = await Browser().StartUrlAsync("Invite", token);
        Assert.DoesNotContain(token, HttpUtility.UrlDecode(url));
        Assert.DoesNotContain("ann@example.test", HttpUtility.UrlDecode(url));
    }

    [Fact]
    public async Task Starting_is_rate_limited()
    {
        var browser = Browser();
        for (var i = 0; i < LoginRateLimit.GoogleStartsPerMinute; i++)
            await browser.StartUrlAsync("Login");
        Assert.Equal(HttpStatusCode.TooManyRequests, (await browser.StartAsync("Login")).StatusCode);
    }

    [Fact]
    public async Task An_unknown_flow_is_a_validation_error()
    {
        Assert.Equal(HttpStatusCode.BadRequest, (await Browser().StartAsync("Nope")).StatusCode);
        var number = await Browser().SendAsync(HttpMethod.Post, "/api/auth/google", new { flow = 7 });
        Assert.Equal("VALIDATION_FAILED", await Code(number));
    }
}

[Collection(DatabaseCollection.Name)]
public class GoogleInviteTests(PostgresFixture fixture) : GoogleTestBase(fixture)
{
    [Fact]
    public async Task An_invite_creates_the_account_with_its_board_and_signs_in()
    {
        var board = new Board { Id = Guid.NewGuid(), Name = "Marketing", Prefix = "MKT", CreatedAt = DateTimeOffset.UtcNow };
        Db.Boards.Add(board);
        await Db.SaveChangesAsync();
        var token = await AddInviteAsync("Ann@Example.test", board.Id, BoardRole.Admin);
        var browser = Browser();

        Assert.Equal("/", await browser.GoAsync("Invite", Ann, token));

        await AssertSignedInAsync(browser, "Ann@Example.test");
        var user = await People().SingleAsync();
        Assert.Equal("Ann Peeters", user.DisplayName);
        Assert.Equal(WorkspaceRole.Member, user.WorkspaceRole);
        Assert.Null(user.PasswordHash);
        Assert.Equal(BoardRole.Admin, (await NewContext().BoardMembers.SingleAsync(m => m.UserId == user.Id)).Role);
        Assert.Equal(Ann.Subject, (await NewContext().UserLogins.SingleAsync(l => l.UserId == user.Id)).ProviderKey);

        // From now on, without any link.
        var later = Browser();
        Assert.Equal("/", await later.GoAsync("Login", Ann));
        await AssertSignedInAsync(later, "Ann@Example.test");
        // And the link is used up.
        Assert.Equal("INVITE_INVALID", await Code(await Browser().StartAsync("Invite", token)));
    }

    [Fact]
    public async Task Another_address_is_refused_and_the_link_still_works_with_the_right_one()
    {
        var token = await AddInviteAsync("ann@example.test");
        var browser = Browser();
        var refused = $"/invite?error=GOOGLE_ACCOUNT_MISMATCH#{token}";

        await AssertRefusedAsync(browser, refused, await browser.GoAsync("Invite", new("google-bob", "bob@example.test"), token));
        await AssertRefusedAsync(browser, refused, await browser.GoAsync("Invite", Ann with { EmailVerified = false }, token));
        Assert.Equal(0, await People().CountAsync());

        Assert.Equal("/", await browser.GoAsync("Invite", Ann, token));
    }

    [Fact]
    public async Task An_expired_or_unknown_link_is_refused_before_the_trip()
    {
        var token = await AddInviteAsync("ann@example.test", lifetime: TimeSpan.FromMinutes(-1));
        Assert.Equal("INVITE_INVALID", await Code(await Browser().StartAsync("Invite", token)));
        Assert.Equal("INVITE_INVALID", await Code(await Browser().StartAsync("Invite", "unknown")));
        Assert.Equal("INVITE_INVALID", await Code(await Browser().StartAsync("Invite")));
    }

    [Fact]
    public async Task An_invite_that_expires_during_the_trip_is_refused()
    {
        var token = await AddInviteAsync("ann@example.test");
        var browser = Browser();
        var (code, state) = Google.Approve(await browser.StartUrlAsync("Invite", token), Ann);
        await Db.Invites.ExecuteUpdateAsync(s => s.SetProperty(i => i.ExpiresAt, DateTimeOffset.UtcNow.AddMinutes(-1)));
        await AssertRefusedAsync(browser, $"/invite?error=INVITE_INVALID#{token}", await browser.CallbackAsync($"?code={code}&state={Uri.EscapeDataString(state)}"));
        Assert.Equal(0, await People().CountAsync());
    }

    [Fact]
    public async Task A_Google_account_belongs_to_one_person()
    {
        await AddUserAsync("old@example.test", Ann.Subject);
        var token = await AddInviteAsync("ann@example.test");
        var browser = Browser();
        await AssertRefusedAsync(browser, $"/invite?error=GOOGLE_ACCOUNT_IN_USE#{token}", await browser.GoAsync("Invite", Ann, token));
        Assert.Equal(1, await People().CountAsync());
    }

    [Fact]
    public async Task Two_tabs_accepting_at_once_create_one_account()
    {
        var token = await AddInviteAsync("ann@example.test");
        var tabs = new[] { Browser(), Browser(), Browser() };
        var trips = new List<(GoogleBrowser Browser, string Query)>();
        foreach (var tab in tabs)
        {
            var (code, state) = Google.Approve(await tab.StartUrlAsync("Invite", token), Ann);
            trips.Add((tab, $"?code={code}&state={Uri.EscapeDataString(state)}"));
        }
        // Stopped twice over, like A_double_submit_creates_one_account.
        var ends = await Task.WhenAll(trips.Select(t => t.Browser.CallbackAsync(t.Query)));

        Assert.Single(ends, "/");
        Assert.DoesNotContain(ends, e => e.Contains("GOOGLE_FAILED")); // a clean answer, not an error 500
        Assert.Equal(1, await People().CountAsync());
        Assert.Equal(1, await NewContext().UserLogins.CountAsync(l => l.ProviderKey == Ann.Subject));
    }

    [Theory]
    [InlineData(null, "ann")]
    [InlineData("  ", "ann")]
    public async Task Without_a_name_from_Google_the_address_is_used(string? name, string expected)
    {
        var token = await AddInviteAsync("ann@example.test");
        await Browser().GoAsync("Invite", Ann with { Name = name }, token);
        Assert.Equal(expected, (await People().SingleAsync()).DisplayName);
    }

    [Fact]
    public async Task A_very_long_name_is_cut_without_breaking_an_emoji()
    {
        var token = await AddInviteAsync("ann@example.test");
        await Browser().GoAsync("Invite", Ann with { Name = new string('a', 99) + "😀😀" }, token);
        Assert.Equal(new string('a', 99), (await People().SingleAsync()).DisplayName);
    }

    [Fact]
    public async Task The_invitation_mail_offers_both_ways()
    {
        var admin = await AddUserAsync("admin@example.test", "google-admin", role: WorkspaceRole.Admin);
        var api = CreateApi(cs => new GoogleApiFactory(cs, Google, testAuth: true));
        await api.CreateClient().As(admin.Id).PostAsJsonAsync("/api/invites", new { email = "ann@example.test" });
        var mail = await NewContext().EmailMessages.SingleAsync();
        Assert.Contains("Choose a name and password to get started, or continue with the Google account of ann@example.test", mail.TextBody);
    }

    [Fact]
    public async Task With_Google_on_an_invited_person_can_choose_a_password_instead()
    {
        var token = await AddInviteAsync("ann@example.test");
        var browser = Browser();
        var accepted = await browser.SendAsync(HttpMethod.Post, "/api/invites/accept", new { token, displayName = "Ann", password = "a good long password" });
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        Assert.NotNull((await People().SingleAsync()).PasswordHash);
        Assert.Equal(1, await NewContext().UserLogins.CountAsync()); // only the inviter's

        // The invitation is used up for Google too, and the same address there doesn't get in by itself.
        Assert.Equal("INVITE_INVALID", await Code(await Browser().StartAsync("Invite", token)));
        var google = Browser();
        await AssertRefusedAsync(google, "/login?error=GOOGLE_NOT_CONNECTED", await google.GoAsync("Login", Ann));
    }

    [Fact]
    public async Task An_invite_accepted_with_a_password_during_the_trip_to_Google_makes_one_account()
    {
        var token = await AddInviteAsync("ann@example.test");
        var browser = Browser();
        var (code, state) = Google.Approve(await browser.StartUrlAsync("Invite", token), Ann);
        var accepted = await Browser().SendAsync(HttpMethod.Post, "/api/invites/accept", new { token, displayName = "Ann", password = "a good long password" });
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);

        await AssertRefusedAsync(browser, $"/invite?error=INVITE_INVALID#{token}", await browser.CallbackAsync($"?code={code}&state={Uri.EscapeDataString(state)}"));
        Assert.NotNull((await People().SingleAsync()).PasswordHash);
        Assert.Equal(1, await NewContext().UserLogins.CountAsync());
    }
}

[Collection(DatabaseCollection.Name)]
public class GoogleConnectTests(PostgresFixture fixture) : GoogleTestBase(fixture)
{
    [Fact]
    public async Task An_existing_account_connects_through_the_mailed_link_and_everything_else_ends()
    {
        var user = await AddUserAsync("ann@example.test", role: WorkspaceRole.Admin);
        Db.UserSessions.Add(new UserSession { Id = Guid.NewGuid(), UserId = user.Id, CreatedAt = DateTimeOffset.UtcNow, LastSeenAt = DateTimeOffset.UtcNow });
        Db.CalendarFeeds.Add(new CalendarFeed { UserId = user.Id, TokenHash = "x", CreatedAt = DateTimeOffset.UtcNow });
        Db.McpConnections.Add(new McpConnection { Id = Guid.NewGuid(), UserId = user.Id, ClientName = "Claude", RefreshTokenHash = "x", RefreshExpiresAt = DateTimeOffset.UtcNow.AddDays(1) });
        await Db.SaveChangesAsync();
        var browser = Browser();
        var token = await ConnectTokenAsync(browser, "ann@example.test");

        Assert.Equal("/", await browser.GoAsync("Connect", Ann, token));

        await AssertSignedInAsync(browser, "ann@example.test");
        var after = await NewContext().Users.SingleAsync();
        Assert.Equal((user.Id, WorkspaceRole.Admin), (after.Id, after.WorkspaceRole));
        Assert.Null(after.PasswordHash);
        Assert.NotEqual(user.SecurityStamp, after.SecurityStamp);
        Assert.Equal(1, await NewContext().UserSessions.CountAsync()); // only the new one
        Assert.Equal((0, 0), (await NewContext().McpConnections.CountAsync(), await NewContext().CalendarFeeds.CountAsync()));
        Assert.Equal("CONNECT_LINK_INVALID", await Code(await Browser().StartAsync("Connect", token)));
    }

    [Fact]
    public async Task Connecting_waits_for_someone_signing_in_with_the_password_and_ends_that_too()
    {
        var user = await AddUserAsync("ann@example.test");
        var browser = Browser();
        var token = await ConnectTokenAsync(browser, "ann@example.test");
        var signingIn = NewContext();
        await using var tx = await signingIn.Database.BeginTransactionAsync();
        await signingIn.Database.ExecuteSqlAsync($"""SELECT 1 FROM "Users" WHERE "Id" = {user.Id} FOR NO KEY UPDATE""");
        var old = await TestUsers.AddSessionAsync(signingIn, user);
        var connecting = browser.GoAsync("Connect", Ann, token);
        await WaitingForLockAsync();
        await tx.CommitAsync();
        Assert.Equal("/", await connecting);
        Assert.DoesNotContain(old, await NewContext().UserSessions.Select(s => s.Id).ToListAsync());
        await AssertSignedInAsync(browser, "ann@example.test");
    }

    [Fact]
    public async Task An_account_that_is_being_disabled_is_not_connected()
    {
        var user = await AddUserAsync("ann@example.test");
        var browser = Browser();
        var token = await ConnectTokenAsync(browser, "ann@example.test");
        var disabling = NewContext();
        await using var tx = await disabling.Database.BeginTransactionAsync();
        await disabling.Users.Where(u => u.Id == user.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.IsDisabled, true));
        var connecting = browser.GoAsync("Connect", Ann, token);
        await WaitingForLockAsync();
        await tx.CommitAsync();
        Assert.Contains("error=CONNECT_LINK_INVALID", await connecting);
        Assert.Equal(0, await NewContext().UserLogins.CountAsync());
        Assert.Equal(user.PasswordHash, await NewContext().Users.Select(u => u.PasswordHash).SingleAsync());
    }

    [Fact]
    public async Task Connecting_another_Google_account_replaces_the_first()
    {
        await AddUserAsync("ann@example.test", "google-lost");
        var browser = Browser();
        Assert.Equal("/", await browser.GoAsync("Connect", Ann, await ConnectTokenAsync(browser, "ann@example.test")));
        Assert.Equal(Ann.Subject, (await NewContext().UserLogins.SingleAsync()).ProviderKey);

        var old = Browser();
        await AssertRefusedAsync(old, "/login?error=GOOGLE_NOT_CONNECTED", await old.GoAsync("Login", Ann with { Subject = "google-lost" }));
    }

    [Fact]
    public async Task The_Google_address_must_be_the_accounts_own_and_a_wrong_choice_keeps_the_link()
    {
        await AddUserAsync("ann@example.test");
        var browser = Browser();
        var token = await ConnectTokenAsync(browser, "ann@example.test");
        var refused = $"/connect-account?error=GOOGLE_ACCOUNT_MISMATCH#{token}";

        await AssertRefusedAsync(browser, refused, await browser.GoAsync("Connect", new("google-bob", "bob@example.test"), token));
        await AssertRefusedAsync(browser, refused, await browser.GoAsync("Connect", Ann with { EmailVerified = false }, token));
        Assert.NotNull((await NewContext().Users.SingleAsync()).PasswordHash);

        Assert.Equal("/", await browser.GoAsync("Connect", Ann, token));
    }

    [Fact]
    public async Task A_Google_account_of_someone_else_here_is_refused()
    {
        await AddUserAsync("bob@example.test", Ann.Subject);
        await AddUserAsync("ann@example.test");
        var browser = Browser();
        var token = await ConnectTokenAsync(browser, "ann@example.test");
        await AssertRefusedAsync(browser, $"/connect-account?error=GOOGLE_ACCOUNT_IN_USE#{token}", await browser.GoAsync("Connect", Ann, token));
    }

    [Fact]
    public async Task One_link_used_at_the_same_moment_works_once()
    {
        await AddUserAsync("ann@example.test");
        var token = await ConnectTokenAsync(Browser(), "ann@example.test");
        var trips = new List<(GoogleBrowser Browser, string Query)>();
        for (var i = 0; i < 4; i++)
        {
            var browser = Browser();
            var (code, state) = Google.Approve(await browser.StartUrlAsync("Connect", token), Ann);
            trips.Add((browser, $"?code={code}&state={Uri.EscapeDataString(state)}"));
        }

        var ends = await Task.WhenAll(trips.Select(t => t.Browser.CallbackAsync(t.Query)));

        Assert.Single(ends, e => e == "/");
        Assert.Equal(3, ends.Count(e => e == $"/connect-account?error=CONNECT_LINK_INVALID#{token}"));
        Assert.Equal(1, await NewContext().UserSessions.CountAsync());
    }

    [Fact]
    public async Task An_expired_link_is_refused_also_when_it_expires_during_the_trip()
    {
        await AddUserAsync("ann@example.test");
        var browser = Browser();
        var token = await ConnectTokenAsync(browser, "ann@example.test");
        var (code, state) = Google.Approve(await browser.StartUrlAsync("Connect", token), Ann);
        await Db.PasswordResetTokens.ExecuteUpdateAsync(s => s.SetProperty(t => t.ExpiresAt, DateTimeOffset.UtcNow.AddSeconds(-1)));
        await AssertRefusedAsync(browser, $"/connect-account?error=CONNECT_LINK_INVALID#{token}", await browser.CallbackAsync($"?code={code}&state={Uri.EscapeDataString(state)}"));
        Assert.Equal("CONNECT_LINK_INVALID", await Code(await browser.StartAsync("Connect", token)));
        Assert.Equal(0, await NewContext().UserLogins.CountAsync());
    }

    [Fact]
    public async Task Changing_the_password_ends_an_open_link_also_during_the_trip()
    {
        await AddUserAsync("ann@example.test");
        var owner = Browser();
        Assert.Equal(HttpStatusCode.OK, (await owner.SendAsync(HttpMethod.Post, "/api/auth/login", new { email = "ann@example.test", password = TestUsers.Password })).StatusCode);
        var browser = Browser();
        var token = await ConnectTokenAsync(browser, "ann@example.test");
        var (code, state) = Google.Approve(await browser.StartUrlAsync("Connect", token), Ann);

        Assert.Equal(HttpStatusCode.OK, (await owner.SendAsync(HttpMethod.Post, "/api/auth/change-password", new { currentPassword = TestUsers.Password, newPassword = "a brand new passphrase" })).StatusCode);

        await AssertRefusedAsync(browser, $"/connect-account?error=CONNECT_LINK_INVALID#{token}", await browser.CallbackAsync($"?code={code}&state={Uri.EscapeDataString(state)}"));
        Assert.Equal(0, await NewContext().UserLogins.CountAsync());
        await AssertSignedInAsync(owner, "ann@example.test");
    }

    [Fact]
    public async Task Disabled_during_the_trip_is_refused()
    {
        await AddUserAsync("ann@example.test");
        var browser = Browser();
        var token = await ConnectTokenAsync(browser, "ann@example.test");
        var (code, state) = Google.Approve(await browser.StartUrlAsync("Connect", token), Ann);
        await Db.Users.ExecuteUpdateAsync(s => s.SetProperty(u => u.IsDisabled, true));
        await AssertRefusedAsync(browser, $"/connect-account?error=CONNECT_LINK_INVALID#{token}", await browser.CallbackAsync($"?code={code}&state={Uri.EscapeDataString(state)}"));
        Assert.Equal(0, await NewContext().UserLogins.CountAsync());
    }

    [Fact]
    public async Task Asking_for_a_link_answers_the_same_for_everyone_and_mails_only_enabled_accounts()
    {
        await AddUserAsync("off@example.test", disabled: true);
        foreach (var email in new[] { "off@example.test", "nobody@example.test" })
        {
            var response = await Browser().SendAsync(HttpMethod.Post, "/api/auth/connect-link", new { email });
            Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
            Assert.Equal("", await response.Content.ReadAsStringAsync());
        }
        Assert.Equal(0, await NewContext().EmailMessages.CountAsync());
    }

    [Fact]
    public async Task Choosing_a_password_replaces_Google_and_connecting_replaces_the_password()
    {
        const string password = "a brand new password";
        await AddUserAsync("ann@example.test", Ann.Subject);
        async Task<HttpStatusCode> PasswordLoginAsync(string p) =>
            (await Browser().SendAsync(HttpMethod.Post, "/api/auth/login", new { email = "ann@example.test", password = p })).StatusCode;

        // Without a password nothing signs in, and the answer doesn't tell that this account uses Google.
        var refused = await Browser().SendAsync(HttpMethod.Post, "/api/auth/login", new { email = "ann@example.test", password = TestUsers.Password });
        Assert.Equal((HttpStatusCode.Unauthorized, "INVALID_CREDENTIALS"), (refused.StatusCode, await Code(refused)));
        var ann = Browser();
        Assert.Equal("/", await ann.GoAsync("Login", Ann));
        Assert.Equal("NO_PASSWORD_YET", await Code(await ann.SendAsync(HttpMethod.Post, "/api/auth/change-password", new { currentPassword = "anything", newPassword = password })));

        await Browser().SendAsync(HttpMethod.Post, "/api/auth/forgot-password", new { email = "ann@example.test" });
        Assert.Contains("You sign in with Google now", await LastMailAsync());
        var reset = await TokenFromMailAsync("ann@example.test", "reset-password");
        Assert.Equal(HttpStatusCode.OK, (await Browser().SendAsync(HttpMethod.Post, "/api/auth/reset-password", new { token = reset, password })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, await PasswordLoginAsync(password));
        Assert.Equal(HttpStatusCode.Unauthorized, (await ann.MeAsync()).StatusCode); // the Google session ended
        var google = Browser();
        await AssertRefusedAsync(google, "/login?error=GOOGLE_NOT_CONNECTED", await google.GoAsync("Login", Ann));

        var connect = await ConnectTokenAsync(google, "ann@example.test");
        Assert.Contains("your password here stops working", await LastMailAsync());
        Assert.Equal("/", await google.GoAsync("Connect", Ann, connect));
        Assert.Equal(HttpStatusCode.Unauthorized, await PasswordLoginAsync(password));
    }

    [Fact]
    public async Task Asking_for_one_link_ends_the_other()
    {
        await AddUserAsync("ann@example.test");
        var connect = await ConnectTokenAsync(Browser(), "ann@example.test");
        await Browser().SendAsync(HttpMethod.Post, "/api/auth/forgot-password", new { email = "ann@example.test" });
        Assert.Equal("CONNECT_LINK_INVALID", await Code(await Browser().StartAsync("Connect", connect)));
    }

    [Fact]
    public async Task The_profile_says_which_way_someone_signs_in()
    {
        await AddUserAsync("ann@example.test", Ann.Subject);
        await AddUserAsync("bob@example.test");
        static async Task<bool> HasPasswordAsync(GoogleBrowser b) =>
            JsonDocument.Parse(await (await b.MeAsync()).Content.ReadAsStringAsync()).RootElement.GetProperty("hasPassword").GetBoolean();
        var ann = Browser();
        await ann.GoAsync("Login", Ann);
        Assert.False(await HasPasswordAsync(ann));
        var bob = Browser();
        await bob.SendAsync(HttpMethod.Post, "/api/auth/login", new { email = "bob@example.test", password = TestUsers.Password });
        Assert.True(await HasPasswordAsync(bob));
    }

    private async Task<string> LastMailAsync() =>
        (await NewContext().EmailMessages.OrderByDescending(m => m.CreatedAt).FirstAsync()).TextBody;
}

[Collection(DatabaseCollection.Name)]
public class SignInMethodTests(PostgresFixture fixture) : GoogleTestBase(fixture)
{
    [Theory]
    [InlineData("/api/auth/google")]
    [InlineData("/api/auth/connect-link")]
    public async Task Without_a_setup_the_Google_endpoints_do_not_exist(string path)
    {
        var response = await CreateClient().PostAsJsonAsync(path, new { flow = "Login", email = "ann@example.test" });
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("GOOGLE_SIGN_IN_OFF", await Code(response));
        Assert.Equal(HttpStatusCode.NotFound, (await CreateClient().GetAsync(GoogleSignIn.CallbackPath + "?code=x&state=y")).StatusCode);
    }

    [Fact]
    public async Task The_sign_in_page_learns_whether_Google_is_there()
    {
        static async Task<bool> Google(HttpClient c) =>
            (await c.GetFromJsonAsync<JsonElement>("/api/workspace")).GetProperty("googleSignIn").GetBoolean();
        Assert.False(await Google(CreateClient()));
        Assert.True(await Google(Api.CreateClient()));
    }

    [Theory]
    [InlineData("id", null, "GOOGLE_CLIENT_SECRET is not")]
    [InlineData(" ", "secret", "GOOGLE_CLIENT_ID is not")]
    public void Half_a_setup_refuses_to_start(string? id, string? secret, string message)
    {
        var ex = Assert.Throws<InvalidOperationException>(() => SignInSettings.From(id, secret));
        Assert.Contains(message, ex.Message);
        if (secret is not null) Assert.DoesNotContain("\"" + secret, ex.Message);
    }

    [Fact]
    public async Task The_app_itself_does_not_start_with_half_a_setup()
    {
        await using var api = new ApiFactory().WithWebHostBuilder(b => b.UseSetting("GOOGLE_CLIENT_ID", "id"));
        Assert.Contains("GOOGLE_CLIENT_SECRET is not", Assert.ThrowsAny<Exception>(() => api.CreateClient()).ToString());
    }

    [Fact]
    public void The_secret_is_never_printed() =>
        Assert.DoesNotContain("s3cret", SignInSettings.From("id", "s3cret").ToString());

    private Task BootstrapAsync(string email, string? password = null)
    {
        var scope = Api.Services.CreateScope();
        return scope.ServiceProvider.GetRequiredService<AdminBootstrapper>().RunAsync(email, password, "Ann", CancellationToken.None);
    }

    [Fact]
    public async Task The_first_admin_connects_through_a_mailed_link()
    {
        await BootstrapAsync("ann@example.test");
        var mail = await NewContext().EmailMessages.SingleAsync();
        Assert.Contains("first Workspace Admin", mail.TextBody);
        Assert.DoesNotContain("asked", mail.TextBody); // nobody did
        Assert.InRange((await NewContext().PasswordResetTokens.SingleAsync()).ExpiresAt, DateTimeOffset.UtcNow.AddDays(6), DateTimeOffset.UtcNow.AddDays(8));
        var browser = Browser();
        Assert.Equal("/", await browser.GoAsync("Connect", Ann, await TokenFromMailAsync("ann@example.test", "connect-account")));
        await AssertSignedInAsync(browser, "ann@example.test");
        Assert.Equal(WorkspaceRole.Admin, (await NewContext().Users.SingleAsync()).WorkspaceRole);

        // Connected: from here ADMIN_EMAIL does nothing.
        await BootstrapAsync("mallory@example.test");
        Assert.Equal("ann@example.test", (await NewContext().Users.SingleAsync()).Email);
    }

    [Fact]
    public async Task With_a_password_from_the_environment_the_first_admin_gets_no_mail()
    {
        await BootstrapAsync("ann@example.test", "a good long password");
        Assert.Equal(0, await NewContext().EmailMessages.CountAsync());
        var browser = Browser();
        await browser.SendAsync(HttpMethod.Post, "/api/auth/login", new { email = "ann@example.test", password = "a good long password" });
        await AssertSignedInAsync(browser, "ann@example.test");
        // Their address isn't one waiting to be connected, so ADMIN_EMAIL can't change it.
        await BootstrapAsync("mallory@example.test", "another long password");
        Assert.Equal("ann@example.test", (await NewContext().Users.SingleAsync()).Email);
    }

    [Fact]
    public async Task A_typo_in_the_first_admins_address_can_be_corrected_until_they_connect()
    {
        await BootstrapAsync("an@example.test");
        var wrong = await TokenFromMailAsync("an@example.test", "connect-account");
        await BootstrapAsync("ann@example.test");

        Assert.Equal("CONNECT_LINK_INVALID", await Code(await Browser().StartAsync("Connect", wrong)));
        await TokenFromMailAsync("ann@example.test", "connect-account");
        Assert.Equal(1, await NewContext().Users.CountAsync());
        // Restarting with the same address sends nothing more.
        await BootstrapAsync("ann@example.test");
        Assert.Equal(2, await NewContext().EmailMessages.CountAsync());
    }

    [Fact]
    public async Task A_password_set_later_still_lets_the_first_admin_in_when_the_mail_never_came()
    {
        await BootstrapAsync("ann@example.test");
        var link = await TokenFromMailAsync("ann@example.test", "connect-account");
        await BootstrapAsync("ann@example.test", "a good long password");

        var login = await Api.CreateClient().PostAsJsonAsync("/api/auth/login", new { email = "ann@example.test", password = "a good long password" });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        Assert.Equal("CONNECT_LINK_INVALID", await Code(await Browser().StartAsync("Connect", link))); // one way in at a time
        // From here on the variable is ignored, as before.
        await BootstrapAsync("ann@example.test", "another long password");
        var other = await Api.CreateClient().PostAsJsonAsync("/api/auth/login", new { email = "ann@example.test", password = "another long password" });
        Assert.Equal(HttpStatusCode.Unauthorized, other.StatusCode);
    }

    [Fact]
    public async Task A_password_set_later_changes_nothing_once_the_admin_connected_or_others_joined()
    {
        await BootstrapAsync("ann@example.test");
        await Browser().GoAsync("Connect", Ann, await TokenFromMailAsync("ann@example.test", "connect-account"));
        await BootstrapAsync("ann@example.test", "a good long password");
        Assert.Null((await NewContext().Users.SingleAsync()).PasswordHash);
    }

    [Fact]
    public async Task Switching_an_installation_with_a_password_admin_leaves_that_admin_alone()
    {
        await AddUserAsync("boss@example.test", role: WorkspaceRole.Admin);
        await BootstrapAsync("other@example.test");
        Assert.Equal("boss@example.test", (await NewContext().Users.SingleAsync()).Email);
    }
}
