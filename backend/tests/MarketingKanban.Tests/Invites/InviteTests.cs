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
using Microsoft.EntityFrameworkCore.Infrastructure;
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
        var board = await AddBoardAsync("MKT");
        await As(admin).PostAsJsonAsync($"/api/boards/{board.Id}/invites", new { email = "new@example.test", role = "Member" });
        var first = await TokenFromMailAsync("new@example.test", "invite");
        await Task.Delay(10); // the newest mail must sort last
        await As(admin).PostAsJsonAsync($"/api/boards/{board.Id}/invites", new { email = "new@example.test", role = "Member" });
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

    private Task<HttpResponseMessage> InviteAsync(User by, string email, string workspaceRole = "Member", params (Guid Board, string Role)[] boards) =>
        As(by).PostAsJsonAsync("/api/invites", new { email, workspaceRole, boards = boards.Select(b => new { boardId = b.Board, role = b.Role }) });

    private Task<HttpResponseMessage> InviteToBoardAsync(User by, Board board, string email, string role = "Member") =>
        As(by).PostAsJsonAsync($"/api/boards/{board.Id}/invites", new { email, role });

    [Fact]
    public async Task Boards_and_roles_set_in_the_invite_are_there_at_once()
    {
        var admin = await TestUsers.AddAsync(Db, "admin@example.test", WorkspaceRole.Admin);
        var (mkt, web, hr) = (await AddBoardAsync("MKT"), await AddBoardAsync("WEB"), await AddBoardAsync("HR"));

        Assert.Equal(HttpStatusCode.OK, (await InviteAsync(admin, "new@example.test", "Member", (mkt.Id, "Admin"), (web.Id, "Member"))).StatusCode);

        var mail = await NewContext().EmailMessages.SingleAsync(); // one, whatever the number of boards
        Assert.Contains("You get access to MKT board and WEB board.", mail.TextBody);
        Assert.Equal(HttpStatusCode.OK, (await Accept(await TokenFromMailAsync("new@example.test", "invite"))).StatusCode);
        var user = await NewContext().Users.SingleAsync(u => u.Email == "new@example.test");
        Assert.Equal(WorkspaceRole.Member, user.WorkspaceRole);
        var roles = await NewContext().BoardMembers.Where(m => m.UserId == user.Id).ToDictionaryAsync(m => m.BoardId, m => m.Role);
        Assert.Equal(2, roles.Count);
        Assert.Equal((BoardRole.Admin, BoardRole.Member), (roles[mkt.Id], roles[web.Id]));
        Assert.DoesNotContain(hr.Id, roles.Keys);
    }

    [Fact]
    public async Task Someone_can_be_invited_as_workspace_admin()
    {
        var admin = await TestUsers.AddAsync(Db, "admin@example.test", WorkspaceRole.Admin);
        var board = await AddBoardAsync("MKT");
        await InviteAsync(admin, "new@example.test", "Admin", (board.Id, "Member"));

        Assert.Contains("You will be a Workspace Admin", (await NewContext().EmailMessages.SingleAsync()).TextBody);
        var token = await TokenFromMailAsync("new@example.test", "invite");
        Assert.Equal("Admin", (await Json(await Anonymous().PostAsJsonAsync("/api/invites/lookup", new { token }))).GetProperty("workspaceRole").GetString());
        await Accept(token);

        Assert.Equal(WorkspaceRole.Admin, (await NewContext().Users.SingleAsync(u => u.Email == "new@example.test")).WorkspaceRole);
        Assert.False(await NewContext().BoardMembers.AnyAsync()); // needs no place on a board
    }

    [Fact]
    public async Task Only_a_workspace_admin_sets_a_workspace_role()
    {
        var lead = await TestUsers.AddAsync(Db, "lead@example.test");
        var board = await AddBoardAsync("MKT", (lead, BoardRole.Admin));

        Assert.Equal(HttpStatusCode.Forbidden, (await InviteAsync(lead, "new@example.test", "Admin")).StatusCode);
        // Extra fields on the board endpoint change nothing.
        await As(lead).PostAsJsonAsync($"/api/boards/{board.Id}/invites", new { email = "new@example.test", role = "Admin", workspaceRole = "Admin" });
        await Accept(await TokenFromMailAsync("new@example.test", "invite"));

        Assert.Equal(WorkspaceRole.Member, (await NewContext().Users.SingleAsync(u => u.Email == "new@example.test")).WorkspaceRole);
    }

    [Fact]
    public async Task An_open_invite_is_not_replaced_silently()
    {
        var admin = await TestUsers.AddAsync(Db, "admin@example.test", WorkspaceRole.Admin);
        await InviteAsync(admin, "new@example.test");
        var token = await TokenFromMailAsync("new@example.test", "invite");

        Assert.Equal("ALREADY_INVITED", await Code(await InviteAsync(admin, "NEW@example.test", "Admin")));

        Assert.Equal(1, await NewContext().EmailMessages.CountAsync());
        await Accept(token);
        Assert.Equal(WorkspaceRole.Member, (await NewContext().Users.SingleAsync(u => u.Email == "new@example.test")).WorkspaceRole);
    }

    [Fact]
    public async Task Inviting_from_a_board_adds_it_to_the_open_invite_and_tells_the_board_admin_nothing()
    {
        var admin = await TestUsers.AddAsync(Db, "admin@example.test", WorkspaceRole.Admin);
        var lead = await TestUsers.AddAsync(Db, "lead@example.test");
        var hr = await AddBoardAsync("HR");
        var mkt = await AddBoardAsync("MKT", (lead, BoardRole.Admin));
        await InviteAsync(admin, "new@example.test", "Member", (hr.Id, "Admin"));
        var old = await TokenFromMailAsync("new@example.test", "invite");
        await Db.Invites.ExecuteUpdateAsync(s => s.SetProperty(i => i.ExpiresAt, DateTimeOffset.UtcNow.AddDays(1)));
        await Task.Delay(10);

        var known = await (await InviteToBoardAsync(lead, mkt, "new@example.test")).Content.ReadAsStringAsync();
        var unknown = await (await InviteToBoardAsync(lead, mkt, "other@example.test")).Content.ReadAsStringAsync();

        Assert.Equal(unknown.Replace("other@", "new@"), known); // the same answer as for someone never invited
        Assert.Equal("INVITE_INVALID", await Code(await Accept(old)));
        Assert.True((await NewContext().Invites.SingleAsync(i => i.Email == "new@example.test")).ExpiresAt > DateTimeOffset.UtcNow.AddDays(6));
        await Accept(await TokenFromMailAsync("new@example.test", "invite"));
        var roles = await NewContext().BoardMembers.Where(m => m.User.Email == "new@example.test").ToDictionaryAsync(m => m.BoardId, m => m.Role);
        Assert.Equal((BoardRole.Admin, BoardRole.Member), (roles[hr.Id], roles[mkt.Id]));
    }

    [Fact]
    public async Task A_board_admin_cannot_send_an_open_admin_invite_again_or_make_it_last_longer()
    {
        var admin = await TestUsers.AddAsync(Db, "admin@example.test", WorkspaceRole.Admin);
        var lead = await TestUsers.AddAsync(Db, "lead@example.test");
        var mkt = await AddBoardAsync("MKT", (lead, BoardRole.Admin));
        await InviteAsync(admin, "new@example.test", "Admin");
        var link = await TokenFromMailAsync("new@example.test", "invite");
        var ends = DateTimeOffset.UtcNow.AddDays(1);
        await Db.Invites.ExecuteUpdateAsync(s => s.SetProperty(i => i.ExpiresAt, ends));

        var known = await (await InviteToBoardAsync(lead, mkt, "new@example.test")).Content.ReadAsStringAsync();
        var unknown = await (await InviteToBoardAsync(lead, mkt, "other@example.test")).Content.ReadAsStringAsync();
        Assert.Equal(unknown.Replace("other@", "new@"), known);
        Assert.Equal(ends, (await NewContext().Invites.SingleAsync(i => i.Email == "new@example.test")).ExpiresAt, TimeSpan.FromMilliseconds(1));
        Assert.Equal(1, await NewContext().EmailMessages.CountAsync(m => m.To == "new@example.test"));

        // A Workspace Admin can, also from a board.
        await InviteToBoardAsync(admin, mkt, "new@example.test");
        Assert.True((await NewContext().Invites.SingleAsync(i => i.Email == "new@example.test")).ExpiresAt > DateTimeOffset.UtcNow.AddDays(6));
        Assert.Equal("INVITE_INVALID", await Code(await Accept(link)));
        await Accept(await TokenFromMailAsync("new@example.test", "invite"));
        Assert.Equal(WorkspaceRole.Admin, (await NewContext().Users.SingleAsync(u => u.Email == "new@example.test")).WorkspaceRole);
    }

    [Fact]
    public async Task A_board_added_to_an_open_invite_keeps_the_address_it_was_made_for()
    {
        var admin = await TestUsers.AddAsync(Db, "admin@example.test", WorkspaceRole.Admin);
        var lead = await TestUsers.AddAsync(Db, "lead@example.test");
        var mkt = await AddBoardAsync("MKT", (lead, BoardRole.Admin));
        await InviteAsync(admin, "sam@example.test");
        // Uppercased, the long s is an S too: the same person to us, maybe another mailbox elsewhere.
        var response = await InviteToBoardAsync(lead, mkt, "\u017Fam@example.test");
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        Assert.Equal(["sam@example.test", "sam@example.test"], await NewContext().EmailMessages.Select(m => m.To).ToListAsync());
        Assert.Equal("sam@example.test", (await NewContext().Invites.SingleAsync()).Email);
    }

    [Fact]
    public async Task A_board_admin_cannot_bring_an_expired_admin_invite_back_to_life()
    {
        var admin = await TestUsers.AddAsync(Db, "admin@example.test", WorkspaceRole.Admin);
        var lead = await TestUsers.AddAsync(Db, "lead@example.test");
        var mkt = await AddBoardAsync("MKT", (lead, BoardRole.Admin));
        await InviteAsync(admin, "new@example.test", "Admin");
        await Db.Invites.ExecuteUpdateAsync(s => s.SetProperty(i => i.ExpiresAt, DateTimeOffset.UtcNow.AddSeconds(-1)));
        await Task.Delay(10);

        await InviteToBoardAsync(lead, mkt, "new@example.test");
        await Accept(await TokenFromMailAsync("new@example.test", "invite"));

        var user = await NewContext().Users.SingleAsync(u => u.Email == "new@example.test");
        Assert.Equal(WorkspaceRole.Member, user.WorkspaceRole);
        Assert.Equal(1, await NewContext().BoardMembers.CountAsync(m => m.UserId == user.Id));
    }

    [Fact]
    public async Task An_expired_invite_can_be_sent_again_with_other_rights()
    {
        var admin = await TestUsers.AddAsync(Db, "admin@example.test", WorkspaceRole.Admin);
        var (mkt, web) = (await AddBoardAsync("MKT"), await AddBoardAsync("WEB"));
        await InviteAsync(admin, "new@example.test", "Member", (mkt.Id, "Admin"));
        await Db.Invites.ExecuteUpdateAsync(s => s.SetProperty(i => i.ExpiresAt, DateTimeOffset.UtcNow.AddSeconds(-1)));

        Assert.Equal(HttpStatusCode.OK, (await InviteAsync(admin, "new@example.test", "Member", (web.Id, "Member"))).StatusCode);

        Assert.Equal(web.Id, (await NewContext().InviteBoards.SingleAsync()).BoardId);
        Assert.Equal(1, await NewContext().Invites.CountAsync());
    }

    [Fact]
    public async Task Boards_inviting_the_same_person_at_the_same_moment_make_one_invite_with_all_of_them()
    {
        var admin = await TestUsers.AddAsync(Db, "admin@example.test", WorkspaceRole.Admin);
        var boards = new List<Board>();
        foreach (var prefix in new[] { "MKT", "WEB", "HR", "OPS", "LAW" })
            boards.Add(await AddBoardAsync(prefix));

        var responses = await Task.WhenAll(boards.Select(b => InviteToBoardAsync(admin, b, "new@example.test")));

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        Assert.Equal(1, await NewContext().Invites.CountAsync());
        Assert.Equal(5, await NewContext().InviteBoards.CountAsync());
    }

    [Fact]
    public async Task A_board_added_while_the_person_accepts_is_never_lost()
    {
        var admin = await TestUsers.AddAsync(Db, "admin@example.test", WorkspaceRole.Admin);
        var (mkt, web) = (await AddBoardAsync("MKT"), await AddBoardAsync("WEB"));
        for (var i = 0; i < 5; i++) // at most 10 accepts, the limit per minute
        {
            var email = $"new{i}@example.test";
            await InviteToBoardAsync(admin, mkt, email);
            var token = await TokenFromMailAsync(email, "invite");

            var accept = Accept(token);
            var add = InviteToBoardAsync(admin, web, email);
            Assert.Equal(HttpStatusCode.OK, (await add).StatusCode);

            // Either the account was first, and is on both boards; or the invite was, and its new link gives both.
            if ((await accept).StatusCode != HttpStatusCode.OK)
                Assert.Equal(HttpStatusCode.OK, (await Accept(await TokenFromMailAsync(email, "invite"))).StatusCode);
            Assert.Equal(2, await NewContext().BoardMembers.CountAsync(m => m.User.Email == email));
        }
    }

    [Fact]
    public async Task A_board_archived_or_deleted_after_the_invite_does_not_stop_accepting()
    {
        var admin = await TestUsers.AddAsync(Db, "admin@example.test", WorkspaceRole.Admin);
        var (mkt, web) = (await AddBoardAsync("MKT"), await AddBoardAsync("WEB"));
        await InviteAsync(admin, "new@example.test", "Member", (mkt.Id, "Member"), (web.Id, "Member"));
        await As(admin).PostAsync($"/api/boards/{mkt.Id}/archive", null);
        await Db.Boards.Where(b => b.Id == web.Id).ExecuteDeleteAsync();

        Assert.Equal(HttpStatusCode.OK, (await Accept(await TokenFromMailAsync("new@example.test", "invite"))).StatusCode);
        Assert.Equal(mkt.Id, (await NewContext().BoardMembers.SingleAsync(m => m.User.Email == "new@example.test")).BoardId);
    }

    [Fact]
    public async Task Deleting_a_board_ends_the_invites_that_were_only_for_it()
    {
        var admin = await TestUsers.AddAsync(Db, "admin@example.test", WorkspaceRole.Admin);
        var (old, kept) = (await AddBoardAsync("OLD"), await AddBoardAsync("NEW"));
        await InviteToBoardAsync(admin, old, "only@example.test");
        await InviteToBoardAsync(admin, old, "both@example.test");
        await InviteToBoardAsync(admin, kept, "both@example.test");
        await InviteAsync(admin, "admins@example.test", "Member", (old.Id, "Member"));
        var token = await TokenFromMailAsync("only@example.test", "invite");
        await As(admin).PostAsync($"/api/boards/{old.Id}/archive", null);

        Assert.True((await As(admin).DeleteAsync($"/api/boards/{old.Id}")).IsSuccessStatusCode);

        Assert.Equal("INVITE_INVALID", await Code(await Accept(token)));
        Assert.Equal(["admins@example.test", "both@example.test"], await NewContext().Invites.OrderBy(i => i.Email).Select(i => i.Email).ToListAsync());
        Assert.Equal(kept.Id, (await NewContext().InviteBoards.SingleAsync()).BoardId);
    }

    [Fact]
    public async Task Unknown_or_doubled_boards_and_roles_are_refused_and_nothing_is_sent()
    {
        var admin = await TestUsers.AddAsync(Db, "admin@example.test", WorkspaceRole.Admin);
        var board = await AddBoardAsync("MKT");
        foreach (var response in new[]
        {
            await InviteAsync(admin, "new@example.test", "Member", (Guid.NewGuid(), "Member")),
            await InviteAsync(admin, "new@example.test", "Member", (board.Id, "Member"), (board.Id, "Admin")),
            await InviteAsync(admin, "new@example.test", "Owner"),
            await As(admin).PostAsJsonAsync("/api/invites", new { email = "new@example.test", workspaceRole = 7 }),
            await As(admin).PostAsJsonAsync("/api/invites", new { email = "new@example.test", boards = new object?[] { null } }),
        })
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.False(await NewContext().Invites.AnyAsync());
        Assert.False(await NewContext().EmailMessages.AnyAsync());
    }

    [Fact]
    public async Task The_migration_merges_the_open_invites_of_one_person()
    {
        var admin = await TestUsers.AddAsync(Db, "admin@example.test", WorkspaceRole.Admin);
        var (mkt, web, hr) = (await AddBoardAsync("MKT"), await AddBoardAsync("WEB"), await AddBoardAsync("HR"));
        await using var db = NewContext();
        var migrator = db.GetService<Microsoft.EntityFrameworkCore.Migrations.IMigrator>();
        await migrator.MigrateAsync("McpConnections");
        async Task Old(string email, Guid? board, string? role, int days, bool accepted = false) =>
            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO "Invites" ("Id","Email","NormalizedEmail","BoardId","BoardRole","InvitedByUserId","TokenHash","ExpiresAt","CreatedAt","AcceptedAt")
                VALUES (gen_random_uuid(), {email}, upper({email}), {board}, {role}, {admin.Id}, {email + days}, now() + {days} * interval '1 day', now(), {(accepted ? DateTimeOffset.UtcNow : (DateTimeOffset?)null)})
                """);
        await Old("two@x.test", mkt.Id, "Admin", 3);
        await Old("two@x.test", web.Id, "Member", 5);
        await Old("two@x.test", null, null, 1);
        await Old("two@x.test", hr.Id, "Admin", -2); // over: must not come back
        await Old("gone@x.test", mkt.Id, "Member", -3);
        await Old("gone@x.test", web.Id, "Member", -1);
        await Old("done@x.test", hr.Id, "Member", -9, accepted: true);

        await migrator.MigrateAsync();

        var invites = await NewContext().Invites.Include(i => i.Boards).ToDictionaryAsync(i => i.Email);
        Assert.Equal(3, invites.Count);
        var two = invites["two@x.test"];
        Assert.Equal("two@x.test5", two.TokenHash); // the newest link still works
        Assert.True(two.ByWorkspaceAdmin);
        Assert.Equal(WorkspaceRole.Member, two.WorkspaceRole);
        Assert.Equal(new Dictionary<Guid, BoardRole> { [mkt.Id] = BoardRole.Admin, [web.Id] = BoardRole.Member }, two.Boards.ToDictionary(b => b.BoardId, b => b.Role));
        Assert.Equal(2, invites["gone@x.test"].Boards.Count);
        Assert.False(invites["gone@x.test"].ByWorkspaceAdmin);
        Assert.Equal(hr.Id, Assert.Single(invites["done@x.test"].Boards).BoardId);
    }
}
