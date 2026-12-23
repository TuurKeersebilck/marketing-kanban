using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;
using MarketingKanban.Tests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;

namespace MarketingKanban.Tests.Boards;

/// <summary>business-rules#Fields: the order of the ticket's properties, and which ones show (#196).</summary>
[Collection(DatabaseCollection.Name)]
public class BoardFieldTests(PostgresFixture fixture) : DatabaseTestBase(fixture)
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

    /// <summary>A board with the default columns, like one made through the API.</summary>
    private async Task<Board> AddBoardAsync(string prefix, bool archived = false, params (User User, BoardRole Role)[] members)
    {
        var board = new Board { Id = Guid.NewGuid(), Name = $"{prefix} board", Prefix = prefix, IsArchived = archived, CreatedAt = DateTimeOffset.UtcNow };
        foreach (var (name, category, position) in Column.Defaults)
            board.Columns.Add(new Column { Id = Guid.NewGuid(), Name = name, Category = category, Position = position });
        foreach (var (user, role) in members)
            board.Members.Add(new BoardMember { UserId = user.Id, Role = role, AddedAt = DateTimeOffset.UtcNow });
        var db = NewContext();
        db.Boards.Add(board);
        await db.SaveChangesAsync();
        return board;
    }

    private static object Fields(params string[] keys) =>
        new { fields = keys.Select(k => new { key = k.TrimStart('-'), isHidden = k.StartsWith('-') }) };

    private static Task<HttpResponseMessage> Arrange(HttpClient c, Board b, params string[] keys) =>
        c.PutAsJsonAsync($"/api/boards/{b.Id}/fields", Fields(keys));

    /// <summary>As the API lists them: a hidden one with a minus in front.</summary>
    private static string[] FieldsOf(JsonElement board) => [.. board.GetProperty("fields").EnumerateArray()
        .Select(f => (f.GetProperty("isHidden").GetBoolean() ? "-" : "") + f.GetProperty("key").GetString())];

    private static readonly string[] Default = ["assignees", "reporter", "labels", "dueDate", "priority"];

    [Fact]
    public async Task Order_and_visibility_are_saved_for_everyone_and_can_be_reset()
    {
        var admin = await TestUsers.AddAsync(NewContext(), "admin@example.test");
        var member = await TestUsers.AddAsync(NewContext(), "member@example.test");
        var board = await AddBoardAsync("MKT", members: [(admin, BoardRole.Admin), (member, BoardRole.Member)]);
        var other = await AddBoardAsync("HR", members: (admin, BoardRole.Admin));
        Assert.Equal(Default, FieldsOf(await Json(await As(member).GetAsync($"/api/boards/{board.Id}"))));

        string[] wanted = ["priority", "-dueDate", "assignees", "-reporter", "labels"];
        var saved = await Arrange(As(admin), board, wanted);

        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        Assert.Equal(wanted, FieldsOf(await Json(saved)));
        Assert.Equal(wanted, FieldsOf(await Json(await As(member).GetAsync($"/api/boards/{board.Id}"))));
        Assert.Equal(Default, FieldsOf(await Json(await As(admin).GetAsync($"/api/boards/{other.Id}"))));
        Assert.Equal(Default, FieldsOf(await Json(await Arrange(As(admin), board))));
    }

    [Fact]
    public async Task A_field_the_board_has_no_place_for_shows_at_the_end_and_a_gone_one_is_left_out()
    {
        var admin = await TestUsers.AddAsync(NewContext(), "admin@example.test");
        var board = await AddBoardAsync("MKT", members: (admin, BoardRole.Admin));
        // As saved by a version that didn't know the reporter yet, and had a field that is gone now.
        await NewContext().Boards.ExecuteUpdateAsync(s => s
            .SetProperty(b => b.FieldOrder, new[] { "priority", "gone", "labels", "assignees", "dueDate" })
            .SetProperty(b => b.HiddenFields, new[] { "gone", "labels" }));

        Assert.Equal(["priority", "-labels", "assignees", "dueDate", "reporter"], FieldsOf(await Json(await As(admin).GetAsync($"/api/boards/{board.Id}"))));
    }

    [Fact]
    public async Task Unknown_and_doubled_fields_are_refused()
    {
        var admin = await TestUsers.AddAsync(NewContext(), "admin@example.test");
        var board = await AddBoardAsync("MKT", members: (admin, BoardRole.Admin));

        foreach (string[] keys in new[] { new[] { "assignees", "title" }, ["labels", "-labels"], [""] })
            Assert.Equal(HttpStatusCode.BadRequest, (await Arrange(As(admin), board, keys)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await As(admin).PutAsJsonAsync($"/api/boards/{board.Id}/fields", new { fields = new object?[] { null } })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await As(admin).PutAsJsonAsync($"/api/boards/{board.Id}/fields", new { })).StatusCode);

        Assert.Equal(Default, FieldsOf(await Json(await As(admin).GetAsync($"/api/boards/{board.Id}"))));
    }

    [Fact]
    public async Task Only_board_admins_and_not_on_an_archived_board()
    {
        var member = await TestUsers.AddAsync(NewContext(), "member@example.test");
        var admin = await TestUsers.AddAsync(NewContext(), "admin@example.test");
        var outsider = await TestUsers.AddAsync(NewContext(), "outsider@example.test");
        var board = await AddBoardAsync("MKT", members: [(member, BoardRole.Member), (admin, BoardRole.Admin)]);
        var archived = await AddBoardAsync("OLD", archived: true, members: (admin, BoardRole.Admin));

        Assert.Equal(HttpStatusCode.Forbidden, (await Arrange(As(member), board, Default)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Arrange(As(outsider), board, Default)).StatusCode);
        Assert.False((await Arrange(As(admin), archived, Default)).IsSuccessStatusCode);
    }
}
