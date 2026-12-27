using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;
using MarketingKanban.Tests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace MarketingKanban.Tests.Tickets;

/// <summary>business-rules#Notifications: who watches a ticket, automatically and by hand.</summary>
[Collection(DatabaseCollection.Name)]
public class TicketWatcherTests(PostgresFixture fixture) : DatabaseTestBase(fixture)
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 11, 9, 0, 0, TimeSpan.Zero));

    private sealed class Factory(string cs, TimeProvider time) : ApiFactory(cs)
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureServices(services =>
            {
                services.AddTestAuthentication();
                services.AddSingleton(time);
            });
        }
    }

    private Factory? _api;
    private Factory Api => _api ??= CreateApi(cs => new Factory(cs, _time));
    private HttpClient As(User user) => Api.CreateClient().As(user.Id);

    private static async Task<JsonElement> Json(HttpResponseMessage r) =>
        JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement;

    private static async Task<string?> Code(HttpResponseMessage r) => (await Json(r)).GetProperty("code").GetString();

    private User _boardAdmin = null!, _member = null!, _colleague = null!, _outsider = null!, _workspaceAdmin = null!;
    private Board _board = null!, _other = null!;

    private async Task SetUpAsync()
    {
        _boardAdmin = await TestUsers.AddAsync(NewContext(), "boardadmin@example.test");
        _member = await TestUsers.AddAsync(NewContext(), "member@example.test");
        _colleague = await TestUsers.AddAsync(NewContext(), "colleague@example.test");
        _outsider = await TestUsers.AddAsync(NewContext(), "outsider@example.test");
        _workspaceAdmin = await TestUsers.AddAsync(NewContext(), "admin@example.test", WorkspaceRole.Admin);
        _board = await AddBoardAsync("SOC", _member, _colleague);
        _other = await AddBoardAsync("HR", _outsider, _member);
    }

    private async Task<Board> AddBoardAsync(string prefix, params User[] members)
    {
        var board = new Board { Id = Guid.NewGuid(), Name = prefix, Prefix = prefix, CreatedAt = _time.GetUtcNow() };
        foreach (var (name, category, position) in Column.Defaults)
            board.Columns.Add(new Column { Id = Guid.NewGuid(), Name = name, Category = category, Position = position });
        board.Members.Add(new BoardMember { UserId = _boardAdmin.Id, Role = BoardRole.Admin, AddedAt = _time.GetUtcNow() });
        foreach (var member in members)
            board.Members.Add(new BoardMember { UserId = member.Id, Role = BoardRole.Member, AddedAt = _time.GetUtcNow() });
        var db = NewContext();
        db.Boards.Add(board);
        await db.SaveChangesAsync();
        return board;
    }

    private async Task<Guid> AddTicketAsync(Board? board = null, User? by = null)
    {
        var b = board ?? _board;
        var column = await NewContext().Columns.Where(c => c.BoardId == b.Id && c.Name == "To Do").Select(c => c.Id).SingleAsync();
        var r = await As(by ?? _member).PostAsJsonAsync($"/api/boards/{b.Id}/tickets", new { columnId = column, title = "Launch" });
        return (await Json(r)).GetProperty("id").GetGuid();
    }

    private Guid[] WatchersOf(Guid ticket) =>
        NewContext().TicketWatchers.Where(w => w.TicketId == ticket).Select(w => w.UserId).ToArray();

    private Task<HttpResponseMessage> Watch(Guid ticket, User user, User? by = null, Board? board = null) =>
        As(by ?? _member).PostAsJsonAsync($"/api/boards/{(board ?? _board).Id}/tickets/{ticket}/watchers", new { userId = user.Id });

    private Task<HttpResponseMessage> Unwatch(Guid ticket, User user, User? by = null, Board? board = null) =>
        As(by ?? _member).DeleteAsync($"/api/boards/{(board ?? _board).Id}/tickets/{ticket}/watchers/{user.Id}");

    [Fact]
    public async Task The_creator_watches_and_the_ticket_shows_its_watchers()
    {
        await SetUpAsync();
        var ticket = await AddTicketAsync();

        Assert.Equal([_member.Id], WatchersOf(ticket));
        var read = await Json(await As(_colleague).GetAsync($"/api/boards/{_board.Id}/tickets/{ticket}"));
        var watcher = Assert.Single(read.GetProperty("watchers").EnumerateArray());
        Assert.Equal(_member.Id, watcher.GetProperty("id").GetGuid());
        // Lists leave them out: cards don't show them.
        var list = await Json(await As(_colleague).GetAsync($"/api/boards/{_board.Id}/tickets"));
        Assert.Equal(JsonValueKind.Null, list[0].GetProperty("watchers").ValueKind);
    }

    [Fact]
    public async Task Assignees_watch_and_keep_watching_after_unassign()
    {
        await SetUpAsync();
        var ticket = await AddTicketAsync();

        await As(_member).PostAsJsonAsync($"/api/boards/{_board.Id}/tickets/{ticket}/assignees", new { userId = _colleague.Id });
        await As(_member).PostAsJsonAsync($"/api/boards/{_board.Id}/tickets/{ticket}/assignees", new { userId = _member.Id });
        Assert.Equal(new[] { _member.Id, _colleague.Id }.Order(), WatchersOf(ticket).Order());

        await As(_member).DeleteAsync($"/api/boards/{_board.Id}/tickets/{ticket}/assignees/{_colleague.Id}");
        Assert.Contains(_colleague.Id, WatchersOf(ticket));
    }

    [Fact]
    public async Task A_lane_drag_that_assigns_makes_a_watcher_too()
    {
        await SetUpAsync();
        var ticket = await AddTicketAsync();
        var column = await NewContext().Columns.Where(c => c.BoardId == _board.Id && c.Name == "To Do").Select(c => c.Id).SingleAsync();

        var r = await As(_member).PostAsJsonAsync($"/api/boards/{_board.Id}/tickets/{ticket}/move",
            new { columnId = column, lane = new { from = (Guid?)null, to = _colleague.Id } });

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Contains(_colleague.Id, WatchersOf(ticket));
    }

    [Fact]
    public async Task Anyone_on_the_board_adds_and_removes_watchers_including_themselves()
    {
        await SetUpAsync();
        var ticket = await AddTicketAsync();

        Assert.Equal(HttpStatusCode.OK, (await Watch(ticket, _colleague, by: _colleague)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Watch(ticket, _workspaceAdmin)).StatusCode); // sees every board
        var again = await Watch(ticket, _colleague);
        Assert.Equal(HttpStatusCode.OK, again.StatusCode); // already watching: nothing changes
        Assert.Equal(3, (await Json(again)).GetProperty("watchers").GetArrayLength());

        Assert.Equal(HttpStatusCode.OK, (await Unwatch(ticket, _member, by: _colleague)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Unwatch(ticket, _member, by: _colleague)).StatusCode);
        Assert.Equal(new[] { _colleague.Id, _workspaceAdmin.Id }.Order(), WatchersOf(ticket).Order());
    }

    [Fact]
    public async Task Only_people_who_could_be_assigned_can_watch()
    {
        await SetUpAsync();
        var ticket = await AddTicketAsync();
        var disabled = await TestUsers.AddAsync(NewContext(), "gone@example.test", disabled: true);
        var db = NewContext();
        db.BoardMembers.Add(new BoardMember { BoardId = _board.Id, UserId = disabled.Id, Role = BoardRole.Member, AddedAt = _time.GetUtcNow() });
        await db.SaveChangesAsync();

        foreach (var user in new[] { _outsider, disabled })
        {
            var r = await Watch(ticket, user);
            Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
            Assert.Equal("WATCHER_NOT_ALLOWED", await Code(r));
        }
        Assert.Equal([_member.Id], WatchersOf(ticket));
    }

    [Fact]
    public async Task Other_boards_tickets_are_not_found()
    {
        await SetUpAsync();
        var hr = await AddTicketAsync(_other, _outsider);
        var soc = await AddTicketAsync();

        var foreign = await Watch(hr, _member, by: _colleague); // HR ticket through SOC
        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
        Assert.Equal("TICKET_NOT_FOUND", await Code(foreign));
        var notMine = await Watch(soc, _outsider, by: _outsider);
        Assert.Equal(HttpStatusCode.NotFound, notMine.StatusCode);
        Assert.Equal("BOARD_NOT_FOUND", await Code(notMine));
        Assert.Equal(HttpStatusCode.NotFound, (await Unwatch(soc, _member, by: _outsider)).StatusCode);
        Assert.Equal([_member.Id], WatchersOf(soc));
    }

    [Fact]
    public async Task Leaving_a_board_stops_watching_its_tickets_only()
    {
        await SetUpAsync();
        var soc = await AddTicketAsync();
        var hr = await AddTicketAsync(_other);
        await Watch(soc, _workspaceAdmin);

        var r = await As(_boardAdmin).DeleteAsync($"/api/boards/{_board.Id}/members/{_member.Id}");
        Assert.Equal(HttpStatusCode.NoContent, r.StatusCode);
        Assert.Equal([_workspaceAdmin.Id], WatchersOf(soc));
        Assert.Equal([_member.Id], WatchersOf(hr)); // still on HR

        // A Workspace Admin still sees the board: stays a watcher (like assignments).
        var db = NewContext();
        db.BoardMembers.Add(new BoardMember { BoardId = _board.Id, UserId = _workspaceAdmin.Id, Role = BoardRole.Member, AddedAt = _time.GetUtcNow() });
        await db.SaveChangesAsync();
        await As(_boardAdmin).DeleteAsync($"/api/boards/{_board.Id}/members/{_workspaceAdmin.Id}");
        Assert.Equal([_workspaceAdmin.Id], WatchersOf(soc));
    }

    [Fact]
    public async Task Watching_is_not_a_ticket_change_and_works_on_archived_tickets()
    {
        await SetUpAsync();
        var ticket = await AddTicketAsync();
        await As(_member).PostAsync($"/api/boards/{_board.Id}/tickets/{ticket}/archive", null);
        var before = NewContext().Tickets.AsNoTracking().Single(t => t.Id == ticket);
        var activity = NewContext().TicketActivity.Count(a => a.TicketId == ticket);

        Assert.Equal(HttpStatusCode.OK, (await Watch(ticket, _colleague, by: _colleague)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Unwatch(ticket, _member)).StatusCode);

        var after = NewContext().Tickets.AsNoTracking().Single(t => t.Id == ticket);
        Assert.Equal((before.Version, before.UpdatedAt), (after.Version, after.UpdatedAt));
        Assert.Equal(activity, NewContext().TicketActivity.Count(a => a.TicketId == ticket));
        Assert.Equal([_colleague.Id], WatchersOf(ticket));
    }

    [Fact]
    public async Task A_deleted_ticket_takes_its_watchers()
    {
        await SetUpAsync();
        var ticket = await AddTicketAsync();
        await Watch(ticket, _colleague);

        await As(_member).DeleteAsync($"/api/boards/{_board.Id}/tickets/{ticket}");
        await DeleteForGoodAsync(As(_boardAdmin), ticket);

        Assert.Empty(NewContext().TicketWatchers);
    }
}
