using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;
using MarketingKanban.Tests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;

namespace MarketingKanban.Tests.Tickets;

[Collection(DatabaseCollection.Name)]
public class TicketMoveTests(PostgresFixture fixture) : DatabaseTestBase(fixture)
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

    private User _member = null!;
    private Board _board = null!;

    private async Task SetUpAsync(string prefix = "MKT")
    {
        _member = await TestUsers.AddAsync(NewContext(), $"member-{prefix.ToLowerInvariant()}@example.test");
        _board = await AddBoardAsync(prefix, (_member, BoardRole.Member));
    }

    private async Task<Board> AddBoardAsync(string prefix, params (User User, BoardRole Role)[] members)
    {
        var board = new Board { Id = Guid.NewGuid(), Name = $"{prefix} board", Prefix = prefix, CreatedAt = DateTimeOffset.UtcNow };
        foreach (var (name, category, position) in Column.Defaults)
            board.Columns.Add(new Column { Id = Guid.NewGuid(), Name = name, Category = category, Position = position });
        foreach (var (user, role) in members)
            board.Members.Add(new BoardMember { UserId = user.Id, Role = role, AddedAt = DateTimeOffset.UtcNow });
        var db = NewContext();
        db.Boards.Add(board);
        await db.SaveChangesAsync();
        return board;
    }

    private async Task<Guid> Col(string name, Board? board = null) =>
        await NewContext().Columns.Where(c => c.BoardId == (board ?? _board).Id && c.Name == name).Select(c => c.Id).SingleAsync();

    private async Task<Guid> Add(string title, string column = "To Do")
    {
        var r = await As(_member).PostAsJsonAsync($"/api/boards/{_board.Id}/tickets", new { columnId = await Col(column), title });
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        return (await Json(r)).GetProperty("id").GetGuid();
    }

    private Task<HttpResponseMessage> Move(Guid id, Guid columnId, Guid? beforeId = null, Guid? afterId = null) =>
        As(_member).PostAsJsonAsync($"/api/boards/{_board.Id}/tickets/{id}/move", new { columnId, beforeId, afterId });

    private async Task<List<string>> Titles(string column)
    {
        var id = await Col(column);
        return await NewContext().Tickets.Where(t => t.ColumnId == id && !t.IsArchived)
            .OrderBy(t => t.Position).ThenBy(t => t.Number).Select(t => t.Title).ToListAsync();
    }

    [Fact]
    public async Task A_ticket_moves_within_its_column_to_the_top_the_middle_and_the_bottom()
    {
        await SetUpAsync();
        var a = await Add("a");
        var b = await Add("b");
        var c = await Add("c");
        var toDo = await Col("To Do");

        Assert.Equal(HttpStatusCode.OK, (await Move(c, toDo, afterId: a)).StatusCode);
        Assert.Equal(["c", "a", "b"], await Titles("To Do"));
        await Move(c, toDo, beforeId: a, afterId: b);
        Assert.Equal(["a", "c", "b"], await Titles("To Do"));
        await Move(a, toDo, beforeId: b);
        Assert.Equal(["c", "b", "a"], await Titles("To Do"));
    }

    [Fact]
    public async Task A_move_into_a_done_column_completes_and_logs_and_back_out_reopens()
    {
        await SetUpAsync();
        var t = await Add("t");

        var done = await Json(await Move(t, await Col("Done")));
        var completedAt = done.GetProperty("completedAt").GetDateTimeOffset();
        var stillDone = await Json(await Move(t, await Col("Done")));
        var reopened = await Json(await Move(t, await Col("In Progress")));

        Assert.Equal(await Col("Done"), done.GetProperty("columnId").GetGuid());
        Assert.Equal(completedAt, stillDone.GetProperty("completedAt").GetDateTimeOffset());
        Assert.Equal(JsonValueKind.Null, reopened.GetProperty("completedAt").ValueKind);
        var activity = await NewContext().TicketActivity.Where(a => a.TicketId == t && a.Type == TicketActivityType.StatusChanged)
            .OrderBy(a => a.CreatedAt).Select(a => new { a.OldValue, a.NewValue }).ToListAsync();
        Assert.Equal([("To Do", "Done"), ("Done", "In Progress")], activity.Select(a => (a.OldValue, a.NewValue)));
    }

    [Fact]
    public async Task A_stale_neighbour_falls_back_to_the_other_and_a_lost_one_to_the_bottom()
    {
        await SetUpAsync();
        var a = await Add("a");
        var b = await Add("b");
        var moved = await Add("moved", "Review");
        var gone = await Add("gone", "Review");
        var toDo = await Col("To Do");

        // `gone` isn't in To Do (the client's view is old): anchor on `b`, so it lands right above b.
        await Move(moved, toDo, beforeId: gone, afterId: b);
        Assert.Equal(["a", "moved", "b"], await Titles("To Do"));
        // Dropped at the top of To Do (nothing above) while the ticket below has left: still the top.
        await Move(b, toDo, afterId: gone);
        Assert.Equal(["b", "a", "moved"], await Titles("To Do"));
        // Neither neighbour is in Done: bottom.
        await Move(a, await Col("Done"), beforeId: gone, afterId: b);
        Assert.Equal(["a"], await Titles("Done"));
    }

    [Fact]
    public async Task Archived_tickets_and_foreign_columns_are_refused_and_nothing_moves()
    {
        await SetUpAsync();
        var other = await AddBoardAsync("HR", (_member, BoardRole.Member));
        var t = await Add("t");
        var archived = await Add("archived");
        await As(_member).PostAsync($"/api/boards/{_board.Id}/tickets/{archived}/archive", null);

        var foreign = await Move(t, await Col("To Do", other));
        var archivedMove = await Move(archived, await Col("Done"));
        var self = await Move(t, await Col("Done"), beforeId: t);

        Assert.Equal((HttpStatusCode.NotFound, "COLUMN_NOT_FOUND"), (foreign.StatusCode, await Code(foreign)));
        Assert.Equal((HttpStatusCode.Conflict, "TICKET_ARCHIVED"), (archivedMove.StatusCode, await Code(archivedMove)));
        Assert.Equal(HttpStatusCode.BadRequest, self.StatusCode);
        Assert.Equal(["t"], await Titles("To Do"));
    }

    [Fact]
    public async Task A_move_into_a_gap_with_long_keys_rebalances_the_column_and_keeps_the_order()
    {
        await SetUpAsync();
        var top = await Add("top");
        var next = await Add("next");
        var bottom = await Add("bottom");
        var moved = await Add("moved", "Review");
        // Neighbours whose keys are 50 characters and one step apart, as after hundreds of moves into
        // the same gap: anything between them needs a longer key.
        var db = NewContext();
        await db.Tickets.Where(t => t.Id == top).ExecuteUpdateAsync(u => u.SetProperty(t => t.Position, "a" + new string('0', 48) + "1"));
        await db.Tickets.Where(t => t.Id == next).ExecuteUpdateAsync(u => u.SetProperty(t => t.Position, "a" + new string('0', 48) + "2"));
        await db.Tickets.Where(t => t.Id == bottom).ExecuteUpdateAsync(u => u.SetProperty(t => t.Position, "b"));

        var response = await Move(moved, await Col("To Do"), beforeId: top, afterId: next);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(["top", "moved", "next", "bottom"], await Titles("To Do"));
        var toDo = await Col("To Do");
        var longest = await NewContext().Tickets.Where(t => t.ColumnId == toDo).MaxAsync(t => t.Position.Length);
        Assert.True(longest <= 3, $"fresh short keys, longest {longest}");
    }

    [Fact]
    public async Task A_move_racing_an_edit_never_fails_and_the_edit_keeps_its_version_check()
    {
        await SetUpAsync();
        for (var round = 0; round < 10; round++)
        {
            var t = await Add($"t{round}");
            var read = await Json(await As(_member).GetAsync($"/api/boards/{_board.Id}/tickets/{t}"));
            var version = read.GetProperty("version").GetUInt32();

            var responses = await Task.WhenAll(
                Move(t, await Col("Review")),
                As(_member).PutAsJsonAsync($"/api/boards/{_board.Id}/tickets/{t}", new { title = "edited", description = "", version }));

            Assert.Equal(HttpStatusCode.OK, responses[0].StatusCode);
            Assert.Contains(responses[1].StatusCode, new[] { HttpStatusCode.OK, HttpStatusCode.Conflict });
        }
    }

    private Task<HttpResponseMessage> MoveToBoard(Guid id) =>
        As(_member).PostAsync($"/api/boards/{_board.Id}/tickets/{id}/move-to-board", null);

    [Fact]
    public async Task Move_to_board_puts_a_backlog_ticket_at_the_bottom_of_the_first_unstarted_column()
    {
        await SetUpAsync();
        await Add("existing");
        var idea = await Add("idea", "Backlog");
        await Add("other idea", "Backlog");
        // A second Unstarted column after To Do: "first" is by position, not by name.
        var db = NewContext();
        db.Columns.Add(new Column { Id = Guid.NewGuid(), BoardId = _board.Id, Name = "Ready", Category = ColumnCategory.Unstarted, Position = "z" });
        await db.SaveChangesAsync();

        var response = await MoveToBoard(idea);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(await Col("To Do"), (await Json(response)).GetProperty("columnId").GetGuid());
        Assert.Equal(["existing", "idea"], await Titles("To Do"));
        Assert.Equal(["other idea"], await Titles("Backlog"));
    }

    [Fact]
    public async Task Move_to_board_without_an_unstarted_column_uses_the_first_column_after_the_backlog()
    {
        await SetUpAsync();
        var idea = await Add("idea", "Backlog");
        await NewContext().Columns.Where(c => c.BoardId == _board.Id && c.Category == ColumnCategory.Unstarted)
            .ExecuteUpdateAsync(u => u.SetProperty(c => c.Category, ColumnCategory.Started));

        await MoveToBoard(idea);

        Assert.Equal(["idea"], await Titles("To Do"));
    }

    [Fact]
    public async Task Move_to_board_refuses_a_ticket_that_is_no_longer_in_the_backlog()
    {
        await SetUpAsync();
        var t = await Add("t", "Review");

        var response = await MoveToBoard(t);

        Assert.Equal((HttpStatusCode.Conflict, "TICKET_NOT_IN_BACKLOG"), (response.StatusCode, await Code(response)));
        Assert.Equal(["t"], await Titles("Review"));
    }

    [Fact]
    public async Task Move_to_board_racing_another_move_never_pulls_the_ticket_back()
    {
        await SetUpAsync();
        for (var round = 0; round < 20; round++)
        {
            var t = await Add($"t{round}", "Backlog");

            var responses = await Task.WhenAll(Move(t, await Col("Review")), MoveToBoard(t));

            // Either order is fine, except "moved to Review, then pulled to To Do": move-to-board must see
            // the ticket has left the backlog. Both succeeding means move-to-board ran first.
            Assert.Equal(HttpStatusCode.OK, responses[0].StatusCode);
            var column = await NewContext().Tickets.Where(x => x.Id == t).Select(x => x.ColumnId).SingleAsync();
            Assert.Equal(await Col("Review"), column);
            Assert.Contains(responses[1].StatusCode, new[] { HttpStatusCode.OK, HttpStatusCode.Conflict });
        }
    }

    [Fact]
    public async Task Backlog_tickets_reorder_and_go_back_to_the_backlog_with_a_move()
    {
        await SetUpAsync();
        var a = await Add("a", "Backlog");
        var b = await Add("b", "Backlog");
        var t = await Add("t");
        var backlog = await Col("Backlog");

        await Move(b, backlog, afterId: a);
        await Move(t, backlog);

        Assert.Equal(["b", "a", "t"], await Titles("Backlog"));
    }
}
