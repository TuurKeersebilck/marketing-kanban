using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MarketingKanban.Application.Boards;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;
using MarketingKanban.Tests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace MarketingKanban.Tests.Boards;

/// <summary>Auto-archive of done tickets (#68).</summary>
[Collection(DatabaseCollection.Name)]
public class AutoArchiveTests(PostgresFixture fixture) : DatabaseTestBase(fixture)
{
    // Friday 11 Dec 2026, 10:00 in Brussels.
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

    private User _lead = null!, _ann = null!;
    private Board _board = null!;
    private Guid _todo, _done;

    private async Task SetUpAsync()
    {
        _lead = await TestUsers.AddAsync(NewContext(), "lead@example.test");
        _ann = await TestUsers.AddAsync(NewContext(), "ann@example.test");
        _board = await BoardAsync("SOC");
        _todo = _board.Columns.Single(c => c.Name == "To Do").Id;
        _done = _board.Columns.Single(c => c.Category == ColumnCategory.Done).Id;
    }

    private async Task<Board> BoardAsync(string prefix)
    {
        var board = new Board { Id = Guid.NewGuid(), Name = prefix, Prefix = prefix, CreatedAt = _time.GetUtcNow() };
        foreach (var (name, category, position) in Column.Defaults)
            board.Columns.Add(new Column { Id = Guid.NewGuid(), Name = name, Category = category, Position = position });
        board.Members.Add(new BoardMember { UserId = _lead.Id, Role = BoardRole.Admin, AddedAt = _time.GetUtcNow() });
        board.Members.Add(new BoardMember { UserId = _ann.Id, Role = BoardRole.Member, AddedAt = _time.GetUtcNow() });
        var db = NewContext();
        db.Boards.Add(board);
        await db.SaveChangesAsync();
        return board;
    }

    private async Task<Guid> TicketAsync(Board board, string title, bool done = true)
    {
        var columnId = board.Columns.Single(c => done ? c.Category == ColumnCategory.Done : c.Name == "To Do").Id;
        var r = await As(_lead).PostAsJsonAsync($"/api/boards/{board.Id}/tickets", new { columnId, title });
        return (await Json(r)).GetProperty("id").GetGuid();
    }

    private Task<HttpResponseMessage> SetDaysAsync(Board board, int? days, User? who = null) =>
        As(who ?? _lead).PutAsJsonAsync($"/api/boards/{board.Id}/auto-archive", new { days });

    private async Task<int> Run()
    {
        using var scope = Api.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<AutoArchiveService>().RunAsync(CancellationToken.None);
    }

    private void At(int day, int hh, int mm = 0) =>
        _time.SetUtcNow(new DateTimeOffset(2026, 12, day, hh, mm, 0, TimeSpan.FromHours(1)).ToUniversalTime());

    private bool Archived(Guid ticket) => NewContext().Tickets.AsNoTracking().Single(t => t.Id == ticket).IsArchived;

    [Fact]
    public async Task Done_tickets_go_once_their_board_days_have_passed_and_off_does_nothing()
    {
        await SetUpAsync();
        var other = await BoardAsync("WEB");
        var done = await TicketAsync(_board, "Shipped");
        var open = await TicketAsync(_board, "Still open", done: false);
        var elsewhere = await TicketAsync(other, "Off board");
        Assert.Equal(HttpStatusCode.OK, (await SetDaysAsync(_board, 3)).StatusCode);

        At(13, 23, 59); // two days later: not yet
        Assert.Equal(0, await Run());
        At(14, 0, 1); // the third day has come (workspace time)
        Assert.Equal(1, await Run());

        Assert.True(Archived(done));
        Assert.False(Archived(open));
        Assert.False(Archived(elsewhere)); // WEB has it off
        var row = NewContext().TicketActivity.AsNoTracking().Single(a => a.TicketId == done && a.Type == TicketActivityType.Archived);
        Assert.Null(row.ActorId);
        var shown = await Json(await As(_ann).GetAsync($"/api/boards/{_board.Id}/tickets/{done}/activity"));
        Assert.Contains(shown.EnumerateArray(), a => a.GetProperty("type").GetString() == "Archived" && a.GetProperty("actor").ValueKind == JsonValueKind.Null);
    }

    [Fact]
    public async Task Moved_out_of_done_before_the_deadline_stays()
    {
        await SetUpAsync();
        var id = await TicketAsync(_board, "Reopened");
        await SetDaysAsync(_board, 1);
        await As(_lead).PostAsJsonAsync($"/api/boards/{_board.Id}/tickets/{id}/move", new { columnId = _todo });

        At(20, 9);
        Assert.Equal(0, await Run());
        Assert.False(Archived(id));
    }

    [Fact]
    public async Task A_restored_done_ticket_gets_fresh_days()
    {
        await SetUpAsync();
        var id = await TicketAsync(_board, "Shipped");
        await SetDaysAsync(_board, 2);
        At(13, 8);
        await Run();
        Assert.True(Archived(id));

        await As(_lead).PostAsync($"/api/boards/{_board.Id}/tickets/{id}/restore", null);
        At(14, 8);
        Assert.Equal(0, await Run());
        Assert.False(Archived(id));
        At(15, 8);
        Assert.Equal(1, await Run());
        Assert.True(Archived(id));
    }

    [Fact]
    public async Task Two_runs_at_once_archive_once()
    {
        await SetUpAsync();
        var ids = new List<Guid>();
        for (var i = 0; i < 5; i++)
            ids.Add(await TicketAsync(_board, $"Done {i}"));
        await SetDaysAsync(_board, 1);
        At(12, 8);

        var results = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Run()));

        Assert.Equal(5, results.Sum());
        Assert.Equal(5, NewContext().TicketActivity.Count(a => ids.Contains(a.TicketId) && a.Type == TicketActivityType.Archived));
    }

    [Fact]
    public async Task Settings_show_the_value_and_what_the_next_run_would_archive()
    {
        await SetUpAsync();
        await TicketAsync(_board, "Old");
        At(12, 9);
        await TicketAsync(_board, "New");
        await TicketAsync(_board, "Open", done: false);

        var off = await Json(await As(_lead).GetAsync($"/api/boards/{_board.Id}/auto-archive"));
        Assert.Equal(JsonValueKind.Null, off.GetProperty("days").ValueKind);
        Assert.Equal(0, off.GetProperty("wouldArchive").GetInt32());
        var preview = await Json(await As(_lead).GetAsync($"/api/boards/{_board.Id}/auto-archive?days=1"));
        Assert.Equal(1, preview.GetProperty("wouldArchive").GetInt32());

        var saved = await Json(await SetDaysAsync(_board, 1));
        Assert.Equal(1, saved.GetProperty("days").GetInt32());
        Assert.Equal(1, saved.GetProperty("wouldArchive").GetInt32());
        Assert.Equal(1, (await Json(await As(_lead).GetAsync($"/api/boards/{_board.Id}/auto-archive"))).GetProperty("days").GetInt32());

        Assert.Equal(HttpStatusCode.OK, (await SetDaysAsync(_board, null)).StatusCode);
        Assert.Equal(0, await Run());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(366)]
    public async Task Days_must_be_1_to_365(int days)
    {
        await SetUpAsync();
        var r = await SetDaysAsync(_board, days);
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Equal("VALIDATION_FAILED", (await Json(r)).GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, (await As(_lead).GetAsync($"/api/boards/{_board.Id}/auto-archive?days={days}")).StatusCode);
    }

    [Fact]
    public async Task Members_cant_change_it_and_archived_boards_are_skipped()
    {
        await SetUpAsync();
        var id = await TicketAsync(_board, "Shipped");
        Assert.Equal(HttpStatusCode.Forbidden, (await SetDaysAsync(_board, 1, _ann)).StatusCode);
        await SetDaysAsync(_board, 1);
        await NewContext().Boards.Where(b => b.Id == _board.Id).ExecuteUpdateAsync(s => s.SetProperty(b => b.IsArchived, true));

        At(20, 9);
        Assert.Equal(0, await Run());
        Assert.False(Archived(id));
        // Read-only while archived: the setting can't be changed, not even by a Workspace Admin.
        var admin = await TestUsers.AddAsync(NewContext(), "admin@example.test", WorkspaceRole.Admin);
        Assert.Equal(HttpStatusCode.Forbidden, (await SetDaysAsync(_board, 30)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await SetDaysAsync(_board, 30, admin)).StatusCode);
    }
}
