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
public class BoardTests(PostgresFixture fixture) : DatabaseTestBase(fixture)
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

    private static Task<HttpResponseMessage> Create(HttpClient client, string name, string prefix) =>
        client.PostAsJsonAsync("/api/boards", new { name, prefix });

    private async Task<Board> AddBoardAsync(string prefix, bool archived = false, int ticketCounter = 0, params (User User, BoardRole Role)[] members)
    {
        var board = new Board { Id = Guid.NewGuid(), Name = $"{prefix} board", Prefix = prefix, IsArchived = archived, TicketCounter = ticketCounter, CreatedAt = DateTimeOffset.UtcNow };
        foreach (var (user, role) in members)
            board.Members.Add(new BoardMember { UserId = user.Id, Role = role, AddedAt = DateTimeOffset.UtcNow });
        Db.Boards.Add(board);
        await Db.SaveChangesAsync();
        return board;
    }

    private static List<string> Permissions(JsonElement board) =>
        board.GetProperty("permissions").EnumerateArray().Select(p => p.GetString()!).ToList();

    [Fact]
    public async Task An_admin_creates_a_board_with_the_default_columns_and_becomes_its_board_admin()
    {
        var admin = await TestUsers.AddAsync(Db, "admin@example.test", WorkspaceRole.Admin);

        var response = await Create(As(admin), "  Social media ", " soc ");

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var board = await Json(response);
        Assert.Equal("Social media", board.GetProperty("name").GetString());
        Assert.Equal("SOC", board.GetProperty("prefix").GetString());
        var columns = board.GetProperty("columns").EnumerateArray()
            .Select(c => (c.GetProperty("name").GetString(), c.GetProperty("category").GetString())).ToList();
        Assert.Equal([("Backlog", "Backlog"), ("To Do", "Unstarted"), ("In Progress", "Started"), ("Review", "Started"), ("Done", "Done")], columns);

        var id = board.GetProperty("id").GetGuid();
        var member = await NewContext().BoardMembers.SingleAsync(m => m.BoardId == id);
        Assert.Equal((admin.Id, BoardRole.Admin), (member.UserId, member.Role));
        Assert.Equal($"/api/boards/{id}", response.Headers.Location!.AbsolutePath);
    }

    [Theory]
    [InlineData("M")]
    [InlineData("MARKETS")]
    [InlineData("MK1")]
    [InlineData("MK-T")]
    [InlineData("MKÉ")]
    [InlineData("mkı")] // dotless i: ToUpperInvariant would make it "MKI"
    [InlineData("ſoc")] // long s: would become "SOC"
    [InlineData("")]
    public async Task A_prefix_must_be_2_to_6_letters(string prefix)
    {
        var admin = await TestUsers.AddAsync(Db, "admin@example.test", WorkspaceRole.Admin);

        var response = await Create(As(admin), "Board", prefix);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True((await Json(response)).GetProperty("errors").TryGetProperty("prefix", out _));
        Assert.False(await NewContext().Boards.AnyAsync());
    }

    [Fact]
    public async Task Whitespace_around_a_valid_name_and_prefix_is_trimmed_not_refused()
    {
        var admin = await TestUsers.AddAsync(Db, "admin@example.test", WorkspaceRole.Admin);

        var response = await Create(As(admin), new string('x', 100) + "  ", "  mkt    ");

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal("MKT", (await Json(response)).GetProperty("prefix").GetString());
    }

    [Fact]
    public async Task A_name_is_required()
    {
        var admin = await TestUsers.AddAsync(Db, "admin@example.test", WorkspaceRole.Admin);

        var response = await Create(As(admin), "   ", "MKT");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True((await Json(response)).GetProperty("errors").TryGetProperty("name", out _));
    }

    [Fact]
    public async Task A_prefix_is_unique_whatever_its_case()
    {
        var admin = await TestUsers.AddAsync(Db, "admin@example.test", WorkspaceRole.Admin);
        await AddBoardAsync("MKT");

        var response = await Create(As(admin), "Other", "mkt");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("PREFIX_TAKEN", await Code(response));
    }

    [Fact]
    public async Task Two_boards_created_at_once_with_one_prefix_give_one_board()
    {
        var admin = await TestUsers.AddAsync(Db, "admin@example.test", WorkspaceRole.Admin);

        var responses = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Create(As(admin), "Race", "RACE")));

        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Created);
        Assert.All(responses.Where(r => r.StatusCode != HttpStatusCode.Created), r => Assert.Equal(HttpStatusCode.Conflict, r.StatusCode));
        Assert.Equal(1, await NewContext().Boards.CountAsync());
        Assert.Equal(5, await NewContext().Columns.CountAsync());
    }

    [Fact]
    public async Task A_member_cant_create_boards()
    {
        var member = await TestUsers.AddAsync(Db, "member@example.test");

        var response = await Create(As(member), "Mine", "MINE");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task A_member_lists_only_their_boards_and_an_admin_sees_all_including_archived()
    {
        var admin = await TestUsers.AddAsync(Db, "admin@example.test", WorkspaceRole.Admin);
        var member = await TestUsers.AddAsync(Db, "member@example.test");
        await AddBoardAsync("MKT", members: (member, BoardRole.Member));
        await AddBoardAsync("HR");
        await AddBoardAsync("OLD", archived: true);

        var memberList = (await Json(await As(member).GetAsync("/api/boards"))).EnumerateArray()
            .Select(b => b.GetProperty("prefix").GetString()).ToList();
        var adminList = (await Json(await As(admin).GetAsync("/api/boards"))).EnumerateArray()
            .Select(b => (b.GetProperty("prefix").GetString(), b.GetProperty("isArchived").GetBoolean())).ToList();

        Assert.Equal(["MKT"], memberList);
        Assert.Equal([("HR", false), ("MKT", false), ("OLD", true)], adminList);
    }

    [Fact]
    public async Task Another_board_is_404_for_every_action()
    {
        var member = await TestUsers.AddAsync(Db, "member@example.test");
        var other = await AddBoardAsync("HR");

        var responses = new[]
        {
            await As(member).GetAsync($"/api/boards/{other.Id}"),
            await As(member).PutAsJsonAsync($"/api/boards/{other.Id}", new { name = "Mine", prefix = "HR" }),
            await As(member).PostAsync($"/api/boards/{other.Id}/archive", null),
            await As(member).GetAsync($"/api/boards/{Guid.NewGuid()}"),
        };

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.NotFound, r.StatusCode));
        Assert.All(responses, r => Assert.Equal("BOARD_NOT_FOUND", Code(r).Result));
        Assert.Equal("HR board", (await NewContext().Boards.SingleAsync()).Name);
    }

    [Fact]
    public async Task A_board_member_sees_the_board_but_cant_manage_it()
    {
        var member = await TestUsers.AddAsync(Db, "member@example.test");
        var board = await AddBoardAsync("MKT", members: (member, BoardRole.Member));

        var get = await As(member).GetAsync($"/api/boards/{board.Id}");
        var rename = await As(member).PutAsJsonAsync($"/api/boards/{board.Id}", new { name = "Renamed", prefix = "MKT" });

        Assert.Equal(HttpStatusCode.OK, get.StatusCode);
        Assert.Equal(["BoardView", "TicketCreate", "TicketEdit", "TicketDelete", "TicketComment", "TicketWatch", "RecurringManage", "LabelCreate"], Permissions(await Json(get)));
        Assert.Equal(HttpStatusCode.Forbidden, rename.StatusCode);
    }

    [Fact]
    public async Task A_workspace_admin_renames_and_changes_the_prefix_before_any_ticket()
    {
        var admin = await TestUsers.AddAsync(Db, "admin@example.test", WorkspaceRole.Admin);
        var board = await AddBoardAsync("MKT");

        var response = await As(admin).PutAsJsonAsync($"/api/boards/{board.Id}", new { name = "Marketing", prefix = "mar" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("BoardChangePrefix", Permissions(await Json(response)));
        var stored = await NewContext().Boards.SingleAsync();
        Assert.Equal(("Marketing", "MAR"), (stored.Name, stored.Prefix));
    }

    [Fact]
    public async Task A_board_admin_writes_a_subtitle_that_everyone_on_the_board_sees()
    {
        var boardAdmin = await TestUsers.AddAsync(Db, "lead@example.test");
        var member = await TestUsers.AddAsync(Db, "member@example.test");
        var board = await AddBoardAsync("MKT", members: [(boardAdmin, BoardRole.Admin), (member, BoardRole.Member)]);
        Task<HttpResponseMessage> Put(User user, object body) => As(user).PutAsJsonAsync($"/api/boards/{board.Id}", body);
        async Task<string?> Shown() => (await Json(await As(member).GetAsync($"/api/boards/{board.Id}"))).GetProperty("subtitle").GetString();
        Assert.Null(await Shown());

        // One line, whatever was pasted. Plain text: the page shows it as text, so nothing is taken out.
        var saved = await Put(boardAdmin, new { name = "Marketing", prefix = "MKT", subtitle = "  The <b>plan</b>:\n\t https://example.com/plan?a=1&b=2 \0 " });
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        Assert.Equal("The <b>plan</b>: https://example.com/plan?a=1&b=2", (await Json(saved)).GetProperty("subtitle").GetString());

        // A page from before the subtitle existed doesn't send it: a rename there keeps it.
        Assert.Equal(HttpStatusCode.OK, (await Put(boardAdmin, new { name = "Team", prefix = "MKT" })).StatusCode);
        Assert.Equal("The <b>plan</b>: https://example.com/plan?a=1&b=2", await Shown());

        // And a page that only changes the subtitle doesn't put back a name that someone else changed.
        Assert.Equal(HttpStatusCode.OK, (await Put(boardAdmin, new { subtitle = "Plan" })).StatusCode);
        var only = await NewContext().Boards.SingleAsync();
        Assert.Equal(("Team", "MKT", "Plan"), (only.Name, only.Prefix, only.Subtitle));
        Assert.Equal(HttpStatusCode.BadRequest, (await Put(boardAdmin, new { name = " " })).StatusCode);

        Assert.Equal(HttpStatusCode.Forbidden, (await Put(member, new { name = "Team", prefix = "MKT", subtitle = "Mine" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Put(boardAdmin, new { name = "Team", prefix = "MKT", subtitle = new string('a', Board.MaxSubtitleLength) })).StatusCode);
        var tooLong = await Put(boardAdmin, new { name = "Other", prefix = "MKT", subtitle = new string('b', Board.MaxSubtitleLength + 1) });
        Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);
        Assert.True((await Json(tooLong)).GetProperty("errors").TryGetProperty("subtitle", out _));
        Assert.Equal(new string('a', Board.MaxSubtitleLength), await Shown());

        Assert.Equal(HttpStatusCode.OK, (await Put(boardAdmin, new { name = "Team", prefix = "MKT", subtitle = " \0 " })).StatusCode);
        var stored = await NewContext().Boards.SingleAsync();
        Assert.Equal(("Team", null), (stored.Name, stored.Subtitle));
    }

    [Fact]
    public async Task A_board_admin_renames_but_their_prefix_is_ignored()
    {
        var boardAdmin = await TestUsers.AddAsync(Db, "lead@example.test");
        var board = await AddBoardAsync("MKT", members: (boardAdmin, BoardRole.Admin));
        await AddBoardAsync("HR"); // a board they can't see

        var rename = await As(boardAdmin).PutAsJsonAsync($"/api/boards/{board.Id}", new { name = "Marketing", prefix = "MKT" });
        var free = await As(boardAdmin).PutAsJsonAsync($"/api/boards/{board.Id}", new { name = "Marketing", prefix = "MAR" });
        // Same answer for a prefix in use elsewhere: no probing which prefixes exist.
        var taken = await As(boardAdmin).PutAsJsonAsync($"/api/boards/{board.Id}", new { name = "Social", prefix = "HR" });

        Assert.Equal(
            [HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.OK],
            new[] { rename.StatusCode, free.StatusCode, taken.StatusCode });
        Assert.DoesNotContain("BoardChangePrefix", Permissions(await Json(rename)));
        Assert.Equal("MKT", (await Json(free)).GetProperty("prefix").GetString());
        Assert.Equal("MKT", (await Json(taken)).GetProperty("prefix").GetString());
        var stored = await NewContext().Boards.SingleAsync(b => b.Id == board.Id);
        Assert.Equal(("Social", "MKT"), (stored.Name, stored.Prefix));
    }

    [Fact]
    public async Task A_board_admins_rename_from_a_stale_page_saves_after_a_prefix_change()
    {
        var boardAdmin = await TestUsers.AddAsync(Db, "lead@example.test");
        var admin = await TestUsers.AddAsync(Db, "admin@example.test", WorkspaceRole.Admin);
        var board = await AddBoardAsync("MKT", members: (boardAdmin, BoardRole.Admin));

        var change = await As(admin).PutAsJsonAsync($"/api/boards/{board.Id}", new { name = "MKT board", prefix = "MAR" });
        // Their page still shows MKT.
        var rename = await As(boardAdmin).PutAsJsonAsync($"/api/boards/{board.Id}", new { name = "Marketing", prefix = "MKT" });

        Assert.Equal((HttpStatusCode.OK, HttpStatusCode.OK), (change.StatusCode, rename.StatusCode));
        Assert.Equal("MAR", (await Json(rename)).GetProperty("prefix").GetString());
        var stored = await NewContext().Boards.SingleAsync();
        Assert.Equal(("Marketing", "MAR"), (stored.Name, stored.Prefix));
    }

    [Fact]
    public async Task The_prefix_is_locked_once_the_board_had_a_ticket_but_renaming_still_works()
    {
        var admin = await TestUsers.AddAsync(Db, "admin@example.test", WorkspaceRole.Admin);
        // Counter above 0: ticket keys with this prefix exist (or existed, if all were deleted).
        var board = await AddBoardAsync("MKT", ticketCounter: 3);

        var prefix = await As(admin).PutAsJsonAsync($"/api/boards/{board.Id}", new { name = "MKT board", prefix = "MAR" });
        var rename = await As(admin).PutAsJsonAsync($"/api/boards/{board.Id}", new { name = "Marketing", prefix = "mkt" });

        Assert.Equal(HttpStatusCode.Conflict, prefix.StatusCode);
        Assert.Equal("PREFIX_LOCKED", await Code(prefix));
        Assert.Equal(HttpStatusCode.OK, rename.StatusCode);
        Assert.True((await Json(rename)).GetProperty("prefixLocked").GetBoolean());
        var stored = await NewContext().Boards.SingleAsync();
        Assert.Equal(("Marketing", "MKT"), (stored.Name, stored.Prefix));
    }

    [Fact]
    public async Task Changing_to_a_prefix_in_use_is_refused()
    {
        var admin = await TestUsers.AddAsync(Db, "admin@example.test", WorkspaceRole.Admin);
        var board = await AddBoardAsync("MKT");
        await AddBoardAsync("HR");

        var response = await As(admin).PutAsJsonAsync($"/api/boards/{board.Id}", new { name = "x", prefix = "HR" });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("PREFIX_TAKEN", await Code(response));
    }

    [Fact]
    public async Task Only_a_workspace_admin_archives_and_an_archived_board_is_read_only_until_restored()
    {
        var admin = await TestUsers.AddAsync(Db, "admin@example.test", WorkspaceRole.Admin);
        var boardAdmin = await TestUsers.AddAsync(Db, "lead@example.test");
        var board = await AddBoardAsync("MKT", members: (boardAdmin, BoardRole.Admin));

        var byBoardAdmin = await As(boardAdmin).PostAsync($"/api/boards/{board.Id}/archive", null);
        Assert.Equal(HttpStatusCode.Forbidden, byBoardAdmin.StatusCode);

        var archive = await As(admin).PostAsync($"/api/boards/{board.Id}/archive", null);
        Assert.Equal(HttpStatusCode.OK, archive.StatusCode);
        var archived = await Json(archive);
        Assert.True(archived.GetProperty("isArchived").GetBoolean());
        // Fresh permissions in the same request: only viewing, restoring and deleting are left.
        Assert.Equal(["BoardView", "BoardArchive", "BoardDelete"], Permissions(archived));

        var rename = await As(admin).PutAsJsonAsync($"/api/boards/{board.Id}", new { name = "x", prefix = "MKT" });
        Assert.Equal(HttpStatusCode.Forbidden, rename.StatusCode);
        // Its members still see it, read-only.
        Assert.Equal(["BoardView"], Permissions(await Json(await As(boardAdmin).GetAsync($"/api/boards/{board.Id}"))));

        var restore = await As(admin).PostAsync($"/api/boards/{board.Id}/restore", null);
        Assert.Equal(HttpStatusCode.OK, restore.StatusCode);
        Assert.Contains("BoardManage", Permissions(await Json(restore)));
        Assert.False((await NewContext().Boards.SingleAsync()).IsArchived);
    }

    [Fact]
    public async Task The_database_allows_one_backlog_column_per_board()
    {
        var board = await AddBoardAsync("MKT");
        Db.Columns.Add(new Column { Id = Guid.NewGuid(), BoardId = board.Id, Name = "Backlog", Category = ColumnCategory.Backlog, Position = "a0" });
        await Db.SaveChangesAsync();

        Db.Columns.Add(new Column { Id = Guid.NewGuid(), BoardId = board.Id, Name = "Ideas", Category = ColumnCategory.Backlog, Position = "a1" });

        await Assert.ThrowsAsync<DbUpdateException>(() => Db.SaveChangesAsync());
    }

    [Fact]
    public async Task Column_positions_sort_by_bytes_not_by_language_rules()
    {
        var board = await AddBoardAsync("MKT");
        // In byte order "Z" (0x5A) sorts before "a" (0x61); a linguistic collation would put "a" first.
        foreach (var position in new[] { "a", "Z", "a0", "A" })
            Db.Columns.Add(new Column { Id = Guid.NewGuid(), BoardId = board.Id, Name = position, Category = ColumnCategory.Started, Position = position });
        await Db.SaveChangesAsync();

        var ordered = await NewContext().Columns.OrderBy(c => c.Position).Select(c => c.Position).ToListAsync();

        Assert.Equal(["A", "Z", "a", "a0"], ordered);
    }
}
