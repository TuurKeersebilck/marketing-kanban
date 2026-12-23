using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;
using MarketingKanban.Tests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace MarketingKanban.Tests.Tickets;

/// <summary>business-rules#Tickets: who asked for the work (#194).</summary>
[Collection(DatabaseCollection.Name)]
public class TicketReporterTests(PostgresFixture fixture) : DatabaseTestBase(fixture)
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

    private Task<HttpResponseMessage> SetAsync(User by, Guid ticket, User reporter, Board? board = null) =>
        As(by).PutAsJsonAsync($"/api/boards/{(board ?? _board).Id}/tickets/{ticket}/reporter", new { userId = reporter.Id });

    private async Task<string?> ReporterAsync(Guid ticket) =>
        (await Json(await As(_boardAdmin).GetAsync($"/api/boards/{_board.Id}/tickets/{ticket}"))).GetProperty("reporter").GetProperty("displayName").GetString();

    [Fact]
    public async Task The_creator_is_the_reporter_until_someone_changes_it()
    {
        await SetUpAsync();
        var id = await AddTicketAsync();
        Assert.Equal(_member.DisplayName, await ReporterAsync(id));

        _time.Advance(TimeSpan.FromMinutes(1));
        var changed = await SetAsync(_member, id, _colleague);

        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        var body = await Json(changed);
        Assert.Equal(_colleague.Id, body.GetProperty("reporter").GetProperty("id").GetGuid());
        Assert.Equal(_member.Id, body.GetProperty("createdBy").GetProperty("id").GetGuid()); // a fact: stays
        var row = await NewContext().TicketActivity.SingleAsync(a => a.TicketId == id && a.Type == TicketActivityType.ReporterChanged);
        Assert.Equal((_member.DisplayName, _colleague.DisplayName, (Guid?)_member.Id), (row.OldValue, row.NewValue, row.ActorId));
        Assert.Equal(new[] { _member.Id, _colleague.Id }.Order(), (await NewContext().TicketWatchers.Where(w => w.TicketId == id).Select(w => w.UserId).ToListAsync()).Order());
    }

    [Fact]
    public async Task The_same_reporter_again_changes_nothing()
    {
        await SetUpAsync();
        var id = await AddTicketAsync();
        await As(_member).DeleteAsync($"/api/boards/{_board.Id}/tickets/{id}/watchers/{_member.Id}");

        Assert.Equal(HttpStatusCode.OK, (await SetAsync(_colleague, id, _member)).StatusCode);

        Assert.False(await NewContext().TicketActivity.AnyAsync(a => a.Type == TicketActivityType.ReporterChanged));
        Assert.False(await NewContext().TicketWatchers.AnyAsync(w => w.TicketId == id)); // someone who stopped watching stays off
    }

    [Fact]
    public async Task Only_people_of_the_board_and_workspace_admins_can_be_the_reporter()
    {
        await SetUpAsync();
        var id = await AddTicketAsync();

        var refused = await SetAsync(_member, id, _outsider);
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Equal("REPORTER_NOT_ALLOWED", await Code(refused));
        await using (var db = NewContext())
            await db.Users.Where(u => u.Id == _colleague.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.IsDisabled, true));
        Assert.Equal("REPORTER_NOT_ALLOWED", await Code(await SetAsync(_member, id, _colleague)));
        Assert.Equal(HttpStatusCode.OK, (await SetAsync(_member, id, _workspaceAdmin)).StatusCode);
    }

    [Fact]
    public async Task Not_from_another_board_not_by_an_outsider_and_not_when_archived()
    {
        await SetUpAsync();
        var id = await AddTicketAsync();

        Assert.Equal(HttpStatusCode.NotFound, (await SetAsync(_outsider, id, _member)).StatusCode);
        Assert.Equal("TICKET_NOT_FOUND", await Code(await SetAsync(_member, id, _member, _other)));
        await As(_member).PostAsync($"/api/boards/{_board.Id}/tickets/{id}/archive", null);
        Assert.Equal("TICKET_ARCHIVED", await Code(await SetAsync(_member, id, _colleague)));
        Assert.Equal(_member.DisplayName, await ReporterAsync(id));
    }

    [Fact]
    public async Task A_reporter_who_leaves_the_board_stays_the_reporter_but_stops_watching()
    {
        await SetUpAsync();
        var id = await AddTicketAsync(by: _colleague);

        Assert.True((await As(_boardAdmin).DeleteAsync($"/api/boards/{_board.Id}/members/{_colleague.Id}")).IsSuccessStatusCode);

        Assert.Equal(_colleague.DisplayName, await ReporterAsync(id));
        Assert.False(await NewContext().TicketWatchers.AnyAsync(w => w.TicketId == id));
    }

    [Fact]
    public async Task Lists_leave_the_reporter_out()
    {
        await SetUpAsync();
        await AddTicketAsync();
        var list = await Json(await As(_member).GetAsync($"/api/boards/{_board.Id}/tickets"));
        Assert.Equal(JsonValueKind.Null, list[0].GetProperty("reporter").ValueKind);
    }

    [Fact]
    public async Task Updating_an_installation_makes_the_creator_the_reporter()
    {
        await SetUpAsync();
        var (mine, theirs) = (await AddTicketAsync(), await AddTicketAsync(by: _colleague));
        await using var db = NewContext();
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync("OneInvitePerPerson");

        await migrator.MigrateAsync();

        var reporters = await NewContext().Tickets.ToDictionaryAsync(t => t.Id, t => t.ReporterId);
        Assert.Equal((_member.Id, _colleague.Id), (reporters[mine], reporters[theirs]));
    }
}
