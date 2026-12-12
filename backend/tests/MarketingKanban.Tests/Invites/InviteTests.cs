using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using MarketingKanban.Api.Authorization;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;
using MarketingKanban.Tests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MarketingKanban.Tests.Invites;

/// <summary>Shared setup: an API where tests can act as any user, plus anonymous HTTPS clients for links.</summary>
public abstract class EmailLinkTestBase(PostgresFixture fixture) : DatabaseTestBase(fixture)
{
    /// <summary>
    /// With <paramref name="testAuth"/>, header sign-in replaces the cookie as the default scheme:
    /// acting as a user is easy, but cookies are then never read. Tests that check a session cookie
    /// still works or has ended must use <c>testAuth: false</c>.
    /// </summary>
    protected sealed class Factory(string cs, string environment = "Development", bool testAuth = true) : ApiFactory(cs, environment)
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            if (testAuth)
                builder.ConfigureServices(s => s.AddTestAuthentication());
        }
    }

    /// <summary>Whether <see cref="Api"/> uses header sign-in (see <see cref="Factory"/>).</summary>
    protected virtual bool UseTestAuth => true;

    private ApiFactory? _api;
    protected ApiFactory Api => _api ??= CreateApi(cs => new Factory(cs, testAuth: UseTestAuth));

    /// <summary>A client acting as this user (header scheme), for endpoints that need a signed-in caller.</summary>
    protected HttpClient As(User user) => Api.CreateClient().As(user.Id);

    /// <summary>A browser-like anonymous client: HTTPS so the Secure cookie works, cookies by hand.</summary>
    protected HttpClient Anonymous() => Api.CreateClient(new WebApplicationFactoryClientOptions
        { BaseAddress = new Uri("https://localhost"), HandleCookies = false });

    protected static async Task<JsonElement> Json(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;

    protected static async Task<string?> Code(HttpResponseMessage response) => (await Json(response)).GetProperty("code").GetString();

    /// <summary>The token from the newest mail to this address, as the user would click it.</summary>
    protected async Task<string> TokenFromMailAsync(string to, string path)
    {
        var mail = await NewContext().EmailMessages.Where(m => m.To == to).OrderByDescending(m => m.CreatedAt).FirstAsync();
        var match = Regex.Match(mail.TextBody, $@"/{path}#([A-Za-z0-9_-]+)");
        Assert.True(match.Success, $"No /{path}# link in: {mail.TextBody}");
        return match.Groups[1].Value;
    }

    protected async Task<Board> AddBoardAsync(string prefix, params (User User, BoardRole Role)[] members)
    {
        var board = new Board { Id = Guid.NewGuid(), Name = prefix + " board", Prefix = prefix, CreatedAt = DateTimeOffset.UtcNow };
        foreach (var (user, role) in members)
            board.Members.Add(new BoardMember { UserId = user.Id, Role = role, AddedAt = DateTimeOffset.UtcNow });
        Db.Boards.Add(board);
        await Db.SaveChangesAsync();
        return board;
    }
}

[Collection(DatabaseCollection.Name)]
public class InviteTests(PostgresFixture fixture) : EmailLinkTestBase(fixture)
{
    private Task<HttpResponseMessage> Accept(string token, string name = "New Person", string password = "a good long password") =>
        Anonymous().PostAsJsonAsync("/api/invites/accept", new { token, displayName = name, password });

    [Fact]
    public async Task An_admin_invites_and_the_invitee_signs_up_through_the_link()
    {
        var admin = await TestUsers.AddAsync(Db, "admin@example.test", WorkspaceRole.Admin);

        var invite = await As(admin).PostAsJsonAsync("/api/invites", new { email = "New@Example.test" });
        Assert.Equal(HttpStatusCode.OK, invite.StatusCode);
        Assert.Equal("Invited", (await Json(invite)).GetProperty("outcome").GetString());

        var token = await TokenFromMailAsync("New@Example.test", "invite");
        var row = await NewContext().Invites.SingleAsync();
        Assert.NotEqual(token, row.TokenHash);
        Assert.DoesNotContain(token, row.TokenHash);

        var lookup = await Anonymous().PostAsJsonAsync("/api/invites/lookup", new { token });
        Assert.Equal("New@Example.test", (await Json(lookup)).GetProperty("email").GetString());

        var accept = await Accept(token);
        Assert.Equal(HttpStatusCode.OK, accept.StatusCode);
        Assert.Contains(accept.Headers.GetValues("Set-Cookie"), c => c.StartsWith(AuthCookie.Name));
        var me = await Json(accept);
        Assert.Equal("New Person", me.GetProperty("displayName").GetString());
        Assert.Equal("Member", me.GetProperty("workspaceRole").GetString());

        // The new account can sign in normally, with any casing of the email.
        var login = await Anonymous().PostAsJsonAsync("/api/auth/login", new { email = "new@example.test", password = "a good long password" });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
    }

    [Fact]
    public async Task A_link_works_once()
    {
        var admin = await TestUsers.AddAsync(Db, "admin@example.test", WorkspaceRole.Admin);
        await As(admin).PostAsJsonAsync("/api/invites", new { email = "new@example.test" });
        var token = await TokenFromMailAsync("new@example.test", "invite");
        await Accept(token);

        var again = await Accept(token);

        Assert.Equal(HttpStatusCode.BadRequest, again.StatusCode);
        Assert.Equal("INVITE_INVALID", await Code(again));
        Assert.Equal(1, await NewContext().Users.CountAsync(u => u.NormalizedEmail == "NEW@EXAMPLE.TEST"));
    }

    [Fact]
    public async Task An_expired_link_is_refused()
    {
        var admin = await TestUsers.AddAsync(Db, "admin@example.test", WorkspaceRole.Admin);
        await As(admin).PostAsJsonAsync("/api/invites", new { email = "new@example.test" });
        var token = await TokenFromMailAsync("new@example.test", "invite");
        await Db.Invites.ExecuteUpdateAsync(s => s.SetProperty(i => i.ExpiresAt, DateTimeOffset.UtcNow.AddSeconds(-1)));

        var lookup = await Anonymous().PostAsJsonAsync("/api/invites/lookup", new { token });

        Assert.Equal("INVITE_INVALID", await Code(lookup));
        Assert.Equal("INVITE_INVALID", await Code(await Accept(token)));
    }

    [Fact]
    public async Task Resending_replaces_the_token()
    {
        var admin = await TestUsers.AddAsync(Db, "admin@example.test", WorkspaceRole.Admin);
        await As(admin).PostAsJsonAsync("/api/invites", new { email = "new@example.test" });
        var first = await TokenFromMailAsync("new@example.test", "invite");
        await Task.Delay(10); // the newest mail must sort last
        await As(admin).PostAsJsonAsync("/api/invites", new { email = "new@example.test" });
        var second = await TokenFromMailAsync("new@example.test", "invite");

        Assert.NotEqual(first, second);
        Assert.Equal(1, await NewContext().Invites.CountAsync());
        Assert.Equal(2, await NewContext().EmailMessages.CountAsync());
        Assert.Equal("INVITE_INVALID", await Code(await Accept(first)));
        Assert.Equal(HttpStatusCode.OK, (await Accept(second)).StatusCode);
    }

    [Fact]
    public async Task Accepting_applies_every_open_invite_with_its_board_role()
    {
        var admin = await TestUsers.AddAsync(Db, "admin@example.test", WorkspaceRole.Admin);
        var boardAdmin = await TestUsers.AddAsync(Db, "lead@example.test");
        var mkt = await AddBoardAsync("MKT", (boardAdmin, BoardRole.Admin));
        var web = await AddBoardAsync("WEB");

        Assert.Equal(HttpStatusCode.OK, (await As(boardAdmin).PostAsJsonAsync($"/api/boards/{mkt.Id}/invites", new { email = "new@example.test", role = "Admin" })).StatusCode);
        await As(admin).PostAsJsonAsync($"/api/boards/{web.Id}/invites", new { email = "new@example.test", role = "Member" });
        var token = await TokenFromMailAsync("new@example.test", "invite");

        var lookup = await Json(await Anonymous().PostAsJsonAsync("/api/invites/lookup", new { token }));
        Assert.Equal(["MKT board", "WEB board"], lookup.GetProperty("boards").EnumerateArray().Select(b => b.GetString()));
        await Accept(token);

        var user = await NewContext().Users.SingleAsync(u => u.NormalizedEmail == "NEW@EXAMPLE.TEST");
        var roles = await NewContext().BoardMembers.Where(m => m.UserId == user.Id)
            .ToDictionaryAsync(m => m.BoardId, m => m.Role);
        Assert.Equal(BoardRole.Admin, roles[mkt.Id]);
        Assert.Equal(BoardRole.Member, roles[web.Id]);
        Assert.False(await NewContext().Invites.AnyAsync(i => i.AcceptedAt == null));
    }

    [Fact]
    public async Task Board_admins_invite_only_to_their_own_board()
    {
        var boardAdmin = await TestUsers.AddAsync(Db, "lead@example.test");
        var member = await TestUsers.AddAsync(Db, "member@example.test");
        var own = await AddBoardAsync("MKT", (boardAdmin, BoardRole.Admin), (member, BoardRole.Member));
        var other = await AddBoardAsync("HR");

        var toOther = await As(boardAdmin).PostAsJsonAsync($"/api/boards/{other.Id}/invites", new { email = "x@example.test", role = "Member" });
        var toWorkspace = await As(boardAdmin).PostAsJsonAsync("/api/invites", new { email = "x@example.test" });
        var byMember = await As(member).PostAsJsonAsync($"/api/boards/{own.Id}/invites", new { email = "x@example.test", role = "Member" });

        Assert.Equal(HttpStatusCode.NotFound, toOther.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, toWorkspace.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, byMember.StatusCode);
        Assert.False(await NewContext().Invites.AnyAsync());
        Assert.False(await NewContext().EmailMessages.AnyAsync());
    }

    [Fact]
    public async Task An_existing_account_is_added_to_the_board_directly_and_told()
    {
        var admin = await TestUsers.AddAsync(Db, "admin@example.test", WorkspaceRole.Admin);
        var existing = await TestUsers.AddAsync(Db, "existing@example.test");
        var board = await AddBoardAsync("MKT");

        var response = await As(admin).PostAsJsonAsync($"/api/boards/{board.Id}/invites", new { email = "EXISTING@example.test", role = "Member" });

        Assert.Equal("AddedToBoard", (await Json(response)).GetProperty("outcome").GetString());
        Assert.True(await NewContext().BoardMembers.AnyAsync(m => m.BoardId == board.Id && m.UserId == existing.Id));
        Assert.Equal(1, await NewContext().Users.CountAsync(u => u.NormalizedEmail == "EXISTING@EXAMPLE.TEST"));
        Assert.False(await NewContext().Invites.AnyAsync());
        var mail = await NewContext().EmailMessages.SingleAsync();
        Assert.Equal("existing@example.test", mail.To);
        Assert.Contains("MKT board", mail.Subject);

        var again = await As(admin).PostAsJsonAsync($"/api/boards/{board.Id}/invites", new { email = "existing@example.test", role = "Member" });
        Assert.Equal("ALREADY_MEMBER", await Code(again));
        var toWorkspace = await As(admin).PostAsJsonAsync("/api/invites", new { email = "existing@example.test" });
        Assert.Equal("USER_EXISTS", await Code(toWorkspace));
    }

    [Fact]
    public async Task A_rejected_password_leaves_the_invite_usable()
    {
        var admin = await TestUsers.AddAsync(Db, "admin@example.test", WorkspaceRole.Admin);
        await As(admin).PostAsJsonAsync("/api/invites", new { email = "new@example.test" });
        var token = await TokenFromMailAsync("new@example.test", "invite");

        var shortPassword = await Accept(token, password: "short");

        Assert.Equal(HttpStatusCode.BadRequest, shortPassword.StatusCode);
        Assert.True((await Json(shortPassword)).GetProperty("errors").TryGetProperty("password", out _));
        Assert.Equal(HttpStatusCode.OK, (await Accept(token)).StatusCode);
    }

    [Fact]
    public void Without_APP_URL_production_refuses_to_start()
    {
        var factory = CreateApi(cs => new AppUrlFactory(cs, ""));

        var error = Assert.ThrowsAny<Exception>(() => factory.CreateClient());

        Assert.Contains("APP_URL", error.ToString());
    }

    private sealed class AppUrlFactory(string cs, string appUrl) : ApiFactory(cs, "Production")
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.UseSetting("APP_URL", appUrl);
        }
    }

    [Fact]
    public async Task A_double_submit_creates_one_account()
    {
        var admin = await TestUsers.AddAsync(Db, "admin@example.test", WorkspaceRole.Admin);
        var board = await AddBoardAsync("MKT");
        await As(admin).PostAsJsonAsync($"/api/boards/{board.Id}/invites", new { email = "new@example.test", role = "Member" });
        var token = await TokenFromMailAsync("new@example.test", "invite");

        var responses = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => Accept(token)));

        Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.OK));
        Assert.All(responses.Where(r => r.StatusCode != HttpStatusCode.OK),
            r => Assert.True(r.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Conflict, r.StatusCode.ToString()));
        Assert.Equal(1, await NewContext().Users.CountAsync(u => u.NormalizedEmail == "NEW@EXAMPLE.TEST"));
        Assert.Equal(1, await NewContext().BoardMembers.CountAsync(m => m.BoardId == board.Id));
    }

    [Fact]
    public async Task Two_invites_for_one_email_accepted_at_once_create_one_account()
    {
        var admin = await TestUsers.AddAsync(Db, "admin@example.test", WorkspaceRole.Admin);
        var mkt = await AddBoardAsync("MKT");
        var web = await AddBoardAsync("WEB");
        await As(admin).PostAsJsonAsync($"/api/boards/{mkt.Id}/invites", new { email = "new@example.test", role = "Member" });
        var first = await TokenFromMailAsync("new@example.test", "invite");
        await Task.Delay(10);
        await As(admin).PostAsJsonAsync($"/api/boards/{web.Id}/invites", new { email = "new@example.test", role = "Member" });
        var second = await TokenFromMailAsync("new@example.test", "invite");

        var responses = await Task.WhenAll(Accept(first), Accept(second));

        Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.OK));
        Assert.DoesNotContain(responses, r => r.StatusCode == HttpStatusCode.InternalServerError);
        Assert.Equal(1, await NewContext().Users.CountAsync(u => u.NormalizedEmail == "NEW@EXAMPLE.TEST"));
    }
}
