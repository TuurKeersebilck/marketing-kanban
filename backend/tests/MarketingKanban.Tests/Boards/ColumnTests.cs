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
public class ColumnTests(PostgresFixture fixture) : DatabaseTestBase(fixture)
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

    private async Task<Guid> ColumnId(Board board, string name) =>
        await NewContext().Columns.Where(c => c.BoardId == board.Id && c.Name == name).Select(c => c.Id).SingleAsync();

    private async Task<List<string>> Order(Board board) =>
        await NewContext().Columns.Where(c => c.BoardId == board.Id).OrderBy(c => c.Position).Select(c => c.Name).ToListAsync();

    private static List<(string?, string?)> Columns(JsonElement board) =>
        board.GetProperty("columns").EnumerateArray()
            .Select(c => (c.GetProperty("name").GetString(), c.GetProperty("category").GetString())).ToList();

    private static Task<HttpResponseMessage> Add(HttpClient c, Board b, string name, object category) =>
        c.PostAsJsonAsync($"/api/boards/{b.Id}/columns", new { name, category });

    private static Task<HttpResponseMessage> Update(HttpClient c, Board b, Guid id, string name, object category) =>
        c.PutAsJsonAsync($"/api/boards/{b.Id}/columns/{id}", new { name, category });

    private static Task<HttpResponseMessage> Move(HttpClient c, Board b, Guid id, Guid? afterId) =>
        c.PostAsJsonAsync($"/api/boards/{b.Id}/columns/{id}/move", new { afterId });

    private static Task<HttpResponseMessage> Delete(HttpClient c, Board b, Guid id) =>
        c.DeleteAsync($"/api/boards/{b.Id}/columns/{id}");

    private async Task<(User Admin, Board Board)> BoardWithAdminAsync(string prefix = "MKT")
    {
        var admin = await TestUsers.AddAsync(NewContext(), $"admin-{prefix.ToLowerInvariant()}@example.test");
        return (admin, await AddBoardAsync(prefix, false, (admin, BoardRole.Admin)));
    }

    [Fact]
    public async Task A_board_admin_adds_a_column_at_the_end()
    {
        var (admin, board) = await BoardWithAdminAsync();

        var response = await Add(As(admin), board, "  Blocked ", "Started");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(("Blocked", "Started"), Columns(await Json(response))[^1]);
        Assert.Equal(["Backlog", "To Do", "In Progress", "Review", "Done", "Blocked"], await Order(board));
    }

    [Theory]
    [InlineData("Backlog")]
    [InlineData(99)]
    public async Task A_second_backlog_or_an_unknown_category_is_refused(object category)
    {
        var (admin, board) = await BoardWithAdminAsync();

        var response = await Add(As(admin), board, "Extra", category);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(5, (await Order(board)).Count);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task A_column_needs_a_name(string name)
    {
        var (admin, board) = await BoardWithAdminAsync();

        var response = await Add(As(admin), board, name, "Started");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True((await Json(response)).GetProperty("errors").TryGetProperty("name", out _));
    }

    [Fact]
    public async Task Columns_are_renamed_and_recategorised()
    {
        var (admin, board) = await BoardWithAdminAsync();
        var review = await ColumnId(board, "Review");

        var response = await Update(As(admin), board, review, "Approved", "Done");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains(("Approved", "Done"), Columns(await Json(response)));
    }

    [Fact]
    public async Task The_backlog_column_can_be_renamed_but_never_recategorised_moved_or_deleted()
    {
        var (admin, board) = await BoardWithAdminAsync();
        var backlog = await ColumnId(board, "Backlog");
        var done = await ColumnId(board, "Done");

        Assert.Equal(HttpStatusCode.OK, (await Update(As(admin), board, backlog, "Ideas", "Backlog")).StatusCode);

        var recategorise = await Update(As(admin), board, backlog, "Ideas", "Started");
        var move = await Move(As(admin), board, backlog, done);
        var delete = await Delete(As(admin), board, backlog);
        foreach (var response in new[] { recategorise, move, delete })
        {
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            Assert.Equal("BACKLOG_COLUMN_FIXED", await Code(response));
        }
        Assert.Equal("Ideas", (await Order(board))[0]);
    }

    [Fact]
    public async Task The_last_done_column_cannot_be_deleted_or_recategorised()
    {
        var (admin, board) = await BoardWithAdminAsync();
        var done = await ColumnId(board, "Done");

        var delete = await Delete(As(admin), board, done);
        var recategorise = await Update(As(admin), board, done, "Done", "Started");

        Assert.Equal("LAST_DONE_COLUMN", await Code(delete));
        Assert.Equal("LAST_DONE_COLUMN", await Code(recategorise));
        Assert.Equal(HttpStatusCode.Conflict, delete.StatusCode);
        Assert.Contains("Done", await Order(board));
    }

    [Fact]
    public async Task With_a_second_done_column_one_can_go()
    {
        var (admin, board) = await BoardWithAdminAsync();
        await Add(As(admin), board, "Published", "Done");

        var response = await Delete(As(admin), board, await ColumnId(board, "Done"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(["Backlog", "To Do", "In Progress", "Review", "Published"], await Order(board));
    }

    [Fact]
    public async Task Deleting_both_done_columns_at_once_leaves_one()
    {
        // Without the column lock both requests see the other Done column still there.
        for (var round = 0; round < 5; round++)
        {
            var (admin, board) = await BoardWithAdminAsync($"RC{(char)('A' + round)}");
            await Add(As(admin), board, "Published", "Done");
            var a = await ColumnId(board, "Done");
            var b = await ColumnId(board, "Published");

            await Task.WhenAll(Delete(As(admin), board, a), Delete(As(admin), board, b));

            Assert.Equal(1, await NewContext().Columns.CountAsync(c => c.BoardId == board.Id && c.Category == ColumnCategory.Done));
        }
    }

    [Fact]
    public async Task Columns_move_after_another_or_to_the_front_and_backlog_stays_first()
    {
        var (admin, board) = await BoardWithAdminAsync();
        var done = await ColumnId(board, "Done");
        var toDo = await ColumnId(board, "To Do");
        var review = await ColumnId(board, "Review");

        Assert.Equal(HttpStatusCode.OK, (await Move(As(admin), board, done, null)).StatusCode);
        Assert.Equal(["Backlog", "Done", "To Do", "In Progress", "Review"], await Order(board));

        var response = await Move(As(admin), board, toDo, review);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(["Backlog", "Done", "In Progress", "Review", "To Do"],
            Columns(await Json(response)).Select(c => c.Item1).ToList());

        // Back and forth many times between the same two neighbours: positions keep fitting.
        var inProgress = await ColumnId(board, "In Progress");
        for (var i = 0; i < 30; i++)
            Assert.Equal(HttpStatusCode.OK, (await Move(As(admin), board, i % 2 == 0 ? toDo : review, inProgress)).StatusCode);
        Assert.Equal(5, (await Order(board)).Distinct().Count());
    }

    [Fact]
    public async Task Long_keys_from_many_moves_are_rebalanced_keeping_the_order()
    {
        var (admin, board) = await BoardWithAdminAsync();
        // As if hundreds of moves happened between In Progress and Review: neighbours 50 characters long.
        var db = NewContext();
        var cols = await db.Columns.Where(c => c.BoardId == board.Id).ToDictionaryAsync(c => c.Name);
        cols["In Progress"].Position = "a2" + new string('z', 47) + "1";
        cols["Review"].Position = "a2" + new string('z', 47) + "2";
        await db.SaveChangesAsync();

        var response = await Move(As(admin), board, await ColumnId(board, "Done"), cols["In Progress"].Id);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(["Backlog", "To Do", "In Progress", "Done", "Review"], await Order(board));
        var positions = await NewContext().Columns.Where(c => c.BoardId == board.Id).Select(c => c.Position).ToListAsync();
        Assert.All(positions, p => Assert.True(p.Length <= 2, p));
    }

    [Fact]
    public async Task Two_moves_to_the_same_spot_at_once_get_different_positions()
    {
        var (admin, board) = await BoardWithAdminAsync();
        var toDo = await ColumnId(board, "To Do");
        var review = await ColumnId(board, "Review");
        var done = await ColumnId(board, "Done");

        await Task.WhenAll(Move(As(admin), board, toDo, done), Move(As(admin), board, review, done));

        var positions = await NewContext().Columns.Where(c => c.BoardId == board.Id).Select(c => c.Position).ToListAsync();
        Assert.Equal(positions.Count, positions.Distinct().Count());
    }

    [Fact]
    public async Task Moving_after_itself_or_after_another_boards_column_is_refused()
    {
        var (admin, board) = await BoardWithAdminAsync();
        var (_, other) = await BoardWithAdminAsync("HR");
        var toDo = await ColumnId(board, "To Do");

        Assert.Equal(HttpStatusCode.BadRequest, (await Move(As(admin), board, toDo, toDo)).StatusCode);
        var foreign = await Move(As(admin), board, toDo, await ColumnId(other, "Done"));
        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
        Assert.Equal("COLUMN_NOT_FOUND", await Code(foreign));
    }

    [Fact]
    public async Task A_column_of_another_board_is_not_found_through_this_board()
    {
        var (admin, board) = await BoardWithAdminAsync();
        var (_, other) = await BoardWithAdminAsync("HR");
        var foreignDone = await ColumnId(other, "Review");

        var update = await Update(As(admin), board, foreignDone, "Hacked", "Started");
        var delete = await Delete(As(admin), board, foreignDone);

        Assert.Equal("COLUMN_NOT_FOUND", await Code(update));
        Assert.Equal(HttpStatusCode.NotFound, delete.StatusCode);
        Assert.Contains("Review", await Order(other));
    }

    [Fact]
    public async Task Board_members_get_403_outsiders_404_and_archived_boards_are_read_only()
    {
        var admin = await TestUsers.AddAsync(Db, "admin@example.test", WorkspaceRole.Admin);
        var member = await TestUsers.AddAsync(Db, "member@example.test");
        var outsider = await TestUsers.AddAsync(Db, "out@example.test");
        var board = await AddBoardAsync("MKT", false, (member, BoardRole.Member));
        var archived = await AddBoardAsync("OLD", true);

        Assert.Equal(HttpStatusCode.Forbidden, (await Add(As(member), board, "X", "Started")).StatusCode);
        var asOutsider = await Add(As(outsider), board, "X", "Started");
        Assert.Equal(HttpStatusCode.NotFound, asOutsider.StatusCode);
        Assert.Equal("BOARD_NOT_FOUND", await Code(asOutsider));
        Assert.Equal(HttpStatusCode.Forbidden, (await Add(As(admin), archived, "X", "Started")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Add(As(admin), board, "X", "Started")).StatusCode);
    }
}
