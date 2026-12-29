using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;
using MarketingKanban.Tests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;

namespace MarketingKanban.Tests.Boards;

[Collection(DatabaseCollection.Name)]
public class BoardMemberTests(PostgresFixture fixture) : DatabaseTestBase(fixture)
{
    private sealed class Factory(string cs) : ApiFactory(cs)
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureServices(services => services.AddTestAuthentication());
        }
    }

    private ApiFactory? _api;
    private HttpClient As(User user) => (_api ??= CreateApi(cs => new Factory(cs))).CreateClient().As(user.Id);

    private static async Task<JsonElement> Json(HttpResponseMessage r) =>
        JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement;

    private static async Task<string?> Code(HttpResponseMessage r) => (await Json(r)).GetProperty("code").GetString();

    private async Task<Board> AddBoardAsync(string prefix, bool archived = false, params (User User, BoardRole Role)[] members)
    {
        var board = new Board { Id = Guid.NewGuid(), Name = $"{prefix} board", Prefix = prefix, IsArchived = archived, CreatedAt = DateTimeOffset.UtcNow };
        foreach (var (user, role) in members)
            board.Members.Add(new BoardMember { UserId = user.Id, Role = role, AddedAt = DateTimeOffset.UtcNow });
        var db = NewContext();
        db.Boards.Add(board);
        await db.SaveChangesAsync();
        return board;
    }

    private static Task<HttpResponseMessage> SetRole(HttpClient c, Board b, User u, BoardRole role) =>
        c.PutAsJsonAsync($"/api/boards/{b.Id}/members/{u.Id}", new { role = role.ToString() });

    private static Task<HttpResponseMessage> Remove(HttpClient c, Board b, User u) =>
        c.DeleteAsync($"/api/boards/{b.Id}/members/{u.Id}");

    private async Task<BoardRole?> RoleOf(Board b, User u) =>
        await NewContext().BoardMembers.Where(m => m.BoardId == b.Id && m.UserId == u.Id)
            .Select(m => (BoardRole?)m.Role).SingleOrDefaultAsync();

    private async Task<List<string>> Lookup(User caller, string? q = null)
    {
        var response = await As(caller).GetAsync("/api/users/lookup" + (q is null ? "" : $"?q={Uri.EscapeDataString(q)}"));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await Json(response)).EnumerateArray().Select(u => u.GetProperty("email").GetString()!).ToList();
    }

    [Fact]
    public async Task Members_see_who_is_on_their_board_and_others_get_404()
    {
        var ann = await TestUsers.AddAsync(Db, "ann@example.test");
        var bob = await TestUsers.AddAsync(Db, "bob@example.test");
        var gone = await TestUsers.AddAsync(Db, "aaron@example.test", disabled: true);
        var outsider = await TestUsers.AddAsync(Db, "out@example.test");
        var board = await AddBoardAsync("MKT", false, (ann, BoardRole.Admin), (bob, BoardRole.Member), (gone, BoardRole.Member));

        var response = await As(bob).GetAsync($"/api/boards/{board.Id}/members");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var list = (await Json(response)).EnumerateArray()
            .Select(m => (m.GetProperty("email").GetString(), m.GetProperty("role").GetString(), m.GetProperty("isDisabled").GetBoolean()))
            .ToList();
        Assert.Equal([("ann@example.test", "Admin", false), ("bob@example.test", "Member", false), ("aaron@example.test", "Member", true)], list);

        var forOutsider = await As(outsider).GetAsync($"/api/boards/{board.Id}/members");
        Assert.Equal(HttpStatusCode.NotFound, forOutsider.StatusCode);
        Assert.Equal("BOARD_NOT_FOUND", await Code(forOutsider));
    }

    [Fact]
    public async Task A_board_admin_changes_roles_and_a_board_member_cannot()
    {
        var ann = await TestUsers.AddAsync(Db, "ann@example.test");
        var bob = await TestUsers.AddAsync(Db, "bob@example.test");
        var board = await AddBoardAsync("MKT", false, (ann, BoardRole.Admin), (bob, BoardRole.Member));

        var byMember = await SetRole(As(bob), board, ann, BoardRole.Member);
        Assert.Equal(HttpStatusCode.Forbidden, byMember.StatusCode);

        var promote = await SetRole(As(ann), board, bob, BoardRole.Admin);
        Assert.Equal(HttpStatusCode.OK, promote.StatusCode);
        Assert.Equal("Admin", (await Json(promote)).GetProperty("role").GetString());

        // With two admins, Ann can step down.
        var stepDown = await SetRole(As(ann), board, ann, BoardRole.Member);
        Assert.Equal(HttpStatusCode.OK, stepDown.StatusCode);
        Assert.Equal(BoardRole.Member, await RoleOf(board, ann));
    }

    [Fact]
    public async Task A_board_admin_cannot_take_away_the_last_board_admin()
    {
        var ann = await TestUsers.AddAsync(Db, "ann@example.test");
        var bob = await TestUsers.AddAsync(Db, "bob@example.test");
        var board = await AddBoardAsync("MKT", false, (ann, BoardRole.Admin), (bob, BoardRole.Member));

        var demote = await SetRole(As(ann), board, ann, BoardRole.Member);
        Assert.Equal(HttpStatusCode.Conflict, demote.StatusCode);
        Assert.Equal("LAST_BOARD_ADMIN", await Code(demote));

        var remove = await Remove(As(ann), board, ann);
        Assert.Equal(HttpStatusCode.Conflict, remove.StatusCode);
        Assert.Equal("LAST_BOARD_ADMIN", await Code(remove));
        Assert.Equal(BoardRole.Admin, await RoleOf(board, ann));
    }

    [Fact]
    public async Task A_disabled_board_admin_does_not_count_as_the_other_admin()
    {
        var ann = await TestUsers.AddAsync(Db, "ann@example.test");
        var dave = await TestUsers.AddAsync(Db, "dave@example.test", disabled: true);
        var board = await AddBoardAsync("MKT", false, (ann, BoardRole.Admin), (dave, BoardRole.Admin));

        var demote = await SetRole(As(ann), board, ann, BoardRole.Member);

        Assert.Equal(HttpStatusCode.Conflict, demote.StatusCode);
        Assert.Equal("LAST_BOARD_ADMIN", await Code(demote));
    }

    [Fact]
    public async Task An_undefined_role_number_is_refused()
    {
        var ann = await TestUsers.AddAsync(Db, "ann@example.test");
        var bob = await TestUsers.AddAsync(Db, "bob@example.test");
        var board = await AddBoardAsync("MKT", false, (ann, BoardRole.Admin), (bob, BoardRole.Member));

        var change = await As(ann).PutAsJsonAsync($"/api/boards/{board.Id}/members/{bob.Id}", new { role = 99 });
        var invite = await As(ann).PostAsJsonAsync($"/api/boards/{board.Id}/invites", new { email = "x@example.test", role = 99 });

        Assert.Equal(HttpStatusCode.BadRequest, change.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, invite.StatusCode);
        Assert.Equal(BoardRole.Member, await RoleOf(board, bob));
        Assert.False(await NewContext().Invites.AnyAsync());
    }

    [Fact]
    public async Task A_workspace_admin_can_take_away_the_last_board_admin()
    {
        var admin = await TestUsers.AddAsync(Db, "admin@example.test", WorkspaceRole.Admin);
        var ann = await TestUsers.AddAsync(Db, "ann@example.test");
        var board = await AddBoardAsync("MKT", false, (ann, BoardRole.Admin));

        Assert.Equal(HttpStatusCode.OK, (await SetRole(As(admin), board, ann, BoardRole.Member)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Remove(As(admin), board, ann)).StatusCode);
        Assert.Null(await RoleOf(board, ann));
    }

    [Fact]
    public async Task A_removed_member_loses_the_board()
    {
        var ann = await TestUsers.AddAsync(Db, "ann@example.test");
        var bob = await TestUsers.AddAsync(Db, "bob@example.test");
        var board = await AddBoardAsync("MKT", false, (ann, BoardRole.Admin), (bob, BoardRole.Member));

        Assert.Equal(HttpStatusCode.NoContent, (await Remove(As(ann), board, bob)).StatusCode);

        Assert.Null(await RoleOf(board, bob));
        Assert.Equal(HttpStatusCode.NotFound, (await As(bob).GetAsync($"/api/boards/{board.Id}")).StatusCode);
        var again = await Remove(As(ann), board, bob);
        Assert.Equal(HttpStatusCode.NotFound, again.StatusCode);
        Assert.Equal("MEMBER_NOT_FOUND", await Code(again));
    }

    [Fact]
    public async Task A_board_admin_cannot_touch_members_of_another_board()
    {
        var ann = await TestUsers.AddAsync(Db, "ann@example.test");
        var carl = await TestUsers.AddAsync(Db, "carl@example.test");
        await AddBoardAsync("MKT", false, (ann, BoardRole.Admin));
        var other = await AddBoardAsync("HR", false, (carl, BoardRole.Admin));

        var change = await SetRole(As(ann), other, carl, BoardRole.Member);
        var remove = await Remove(As(ann), other, carl);

        Assert.Equal(HttpStatusCode.NotFound, change.StatusCode);
        Assert.Equal("BOARD_NOT_FOUND", await Code(change));
        Assert.Equal(HttpStatusCode.NotFound, remove.StatusCode);
        Assert.Equal(BoardRole.Admin, await RoleOf(other, carl));
    }

    [Fact]
    public async Task Members_of_an_archived_board_cannot_be_changed()
    {
        var admin = await TestUsers.AddAsync(Db, "admin@example.test", WorkspaceRole.Admin);
        var ann = await TestUsers.AddAsync(Db, "ann@example.test");
        var bob = await TestUsers.AddAsync(Db, "bob@example.test");
        var board = await AddBoardAsync("MKT", true, (ann, BoardRole.Admin), (bob, BoardRole.Member));

        Assert.Equal(HttpStatusCode.Forbidden, (await SetRole(As(ann), board, bob, BoardRole.Admin)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Remove(As(admin), board, bob)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await As(bob).GetAsync($"/api/boards/{board.Id}/members")).StatusCode);
    }

    [Fact]
    public async Task Two_board_admins_demoting_each_other_at_once_leave_one_board_admin()
    {
        // Without the board's lock and the one on the admin rows (either is enough) both requests see the other admin still
        // there and both succeed.
        for (var round = 0; round < 5; round++)
        {
            var a = await TestUsers.AddAsync(NewContext(), $"a{round}@example.test");
            var b = await TestUsers.AddAsync(NewContext(), $"b{round}@example.test");
            var board = await AddBoardAsync($"RC{(char)('A' + round)}", false, (a, BoardRole.Admin), (b, BoardRole.Admin));

            var responses = await Task.WhenAll(
                SetRole(As(a), board, b, BoardRole.Member),
                SetRole(As(b), board, a, BoardRole.Member));

            var admins = await NewContext().BoardMembers.CountAsync(m => m.BoardId == board.Id && m.Role == BoardRole.Admin);
            Assert.Equal(1, admins);
            Assert.Single(responses, r => r.StatusCode == HttpStatusCode.OK);
        }
    }

    [Fact]
    public async Task Adding_by_email_adds_an_existing_user_and_invites_an_unknown_one()
    {
        var ann = await TestUsers.AddAsync(Db, "ann@example.test");
        var bob = await TestUsers.AddAsync(Db, "bob@example.test");
        var board = await AddBoardAsync("MKT", false, (ann, BoardRole.Admin));

        var existing = await As(ann).PostAsJsonAsync($"/api/boards/{board.Id}/invites", new { email = "BOB@example.test", role = "Member" });
        var unknown = await As(ann).PostAsJsonAsync($"/api/boards/{board.Id}/invites", new { email = "new@example.test", role = "Admin" });

        Assert.Equal("AddedToBoard", (await Json(existing)).GetProperty("outcome").GetString());
        Assert.Equal(BoardRole.Member, await RoleOf(board, bob));
        Assert.Equal("Invited", (await Json(unknown)).GetProperty("outcome").GetString());
        Assert.True(await NewContext().Invites.AnyAsync(i => i.Email == "new@example.test" && i.Boards.Any(b => b.BoardId == board.Id && b.Role == BoardRole.Admin)));
    }

    [Fact]
    public async Task An_external_board_admin_only_finds_people_on_their_own_boards()
    {
        var partner = await TestUsers.AddAsync(Db, "partner@agency.test");
        var colleague = await TestUsers.AddAsync(Db, "colleague@agency.test");
        var staff = await TestUsers.AddAsync(Db, "staff@example.test");
        var staffElsewhere = await TestUsers.AddAsync(Db, "secret@example.test");
        var admin = await TestUsers.AddAsync(Db, "admin@example.test", WorkspaceRole.Admin);
        var disabled = await TestUsers.AddAsync(Db, "disabled@agency.test", disabled: true);
        await AddBoardAsync("AGY", false, (partner, BoardRole.Admin), (colleague, BoardRole.Member), (staff, BoardRole.Member), (disabled, BoardRole.Member));
        await AddBoardAsync("HR", false, (staffElsewhere, BoardRole.Admin), (staff, BoardRole.Member));

        Assert.Equal(["colleague@agency.test", "partner@agency.test", "staff@example.test"], await Lookup(partner));
        Assert.Empty(await Lookup(partner, "secret"));
        Assert.Empty(await Lookup(partner, "admin"));
        Assert.Equal(["staff@example.test"], await Lookup(partner, "STAFF"));
        // LIKE wildcards are literal: "%" and "_" don't match everyone.
        Assert.Empty(await Lookup(partner, "%"));
        Assert.Empty(await Lookup(partner, "_"));

        var all = await Lookup(admin);
        Assert.Contains("secret@example.test", all);
        Assert.DoesNotContain("disabled@agency.test", all);
    }

    [Fact]
    public async Task Someone_on_no_board_only_finds_themselves()
    {
        var loner = await TestUsers.AddAsync(Db, "loner@example.test");
        await TestUsers.AddAsync(Db, "other@example.test");

        Assert.Equal(["loner@example.test"], await Lookup(loner));
    }
}
