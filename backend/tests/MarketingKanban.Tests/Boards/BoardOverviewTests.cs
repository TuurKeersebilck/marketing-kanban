using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;
using MarketingKanban.Tests.Infrastructure;
using Microsoft.AspNetCore.Hosting;

namespace MarketingKanban.Tests.Boards;

/// <summary>business-rules#Home (#86): the board overview.</summary>
[Collection(DatabaseCollection.Name)]
public class BoardOverviewTests(PostgresFixture fixture) : DatabaseTestBase(fixture)
{
    private sealed class Factory(string cs) : ApiFactory(cs)
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureServices(services => services.AddTestAuthentication());
        }
    }

    private Factory? _api;
    private Factory Api => _api ??= CreateApi(cs => new Factory(cs));
    private HttpClient As(User user) => Api.CreateClient().As(user.Id);

    private static async Task<JsonElement> Json(HttpResponseMessage r) =>
        JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement;

    private User _admin = null!, _ann = null!, _bob = null!;

    private async Task SetUpAsync()
    {
        _admin = await TestUsers.AddAsync(NewContext(), "admin@example.test", WorkspaceRole.Admin);
        _ann = await TestUsers.AddAsync(NewContext(), "ann@example.test");
        _bob = await TestUsers.AddAsync(NewContext(), "bob@example.test");
    }

    private async Task<Board> BoardAsync(string name, string prefix, params (User User, BoardRole Role)[] members)
    {
        var board = new Board { Id = Guid.NewGuid(), Name = name, Prefix = prefix, CreatedAt = DateTimeOffset.UtcNow };
        foreach (var (column, category, position) in Column.Defaults)
            board.Columns.Add(new Column { Id = Guid.NewGuid(), Name = column, Category = category, Position = position });
        foreach (var (user, role) in members)
            board.Members.Add(new BoardMember { UserId = user.Id, Role = role, AddedAt = DateTimeOffset.UtcNow });
        var db = NewContext();
        db.Boards.Add(board);
        await db.SaveChangesAsync();
        return board;
    }

    private async Task<Guid> TicketAsync(Board board, string column, DateOnly? due = null, User? assignee = null)
    {
        var columnId = board.Columns.Single(c => c.Name == column).Id;
        var t = await Json(await As(_admin).PostAsJsonAsync($"/api/boards/{board.Id}/tickets",
            new { columnId, title = "T", dueDate = due?.ToString("yyyy-MM-dd") }));
        var id = t.GetProperty("id").GetGuid();
        if (assignee is not null)
            await As(_admin).PostAsJsonAsync($"/api/boards/{board.Id}/tickets/{id}/assignees", new { userId = assignee.Id });
        return id;
    }

    private async Task<List<JsonElement>> Overview(User user)
    {
        var r = await As(user).GetAsync("/api/boards/overview");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return (await Json(r)).EnumerateArray().ToList();
    }

    private static int N(JsonElement board, string name) => board.GetProperty(name).GetInt32();

    [Fact]
    public async Task Counts_per_category_mine_and_overdue()
    {
        await SetUpAsync();
        var soc = await BoardAsync("Social", "SOC", (_ann, BoardRole.Member), (_bob, BoardRole.Member));
        var past = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-3);
        await TicketAsync(soc, "Backlog", due: past, assignee: _ann); // not on the board: neither mine nor overdue here
        await TicketAsync(soc, "To Do", due: past, assignee: _ann);
        await TicketAsync(soc, "In Progress", assignee: _bob);
        await TicketAsync(soc, "Review", due: past.AddDays(30));
        await TicketAsync(soc, "Done", due: past, assignee: _ann); // done: never overdue, not mine to do
        var archived = await TicketAsync(soc, "To Do", due: past, assignee: _ann);
        await As(_admin).PostAsync($"/api/boards/{soc.Id}/tickets/{archived}/archive", null);

        var board = Assert.Single(await Overview(_ann));

        Assert.Equal("SOC", board.GetProperty("prefix").GetString());
        Assert.Equal((1, 3, 1, 1, 1),
            (N(board, "backlog"), N(board, "open"), N(board, "done"), N(board, "mine"), N(board, "overdue")));
        Assert.Equal(1, N(Assert.Single(await Overview(_bob)), "mine"));
    }

    [Fact]
    public async Task Overdue_starts_the_day_after_the_due_date_in_workspace_time()
    {
        await SetUpAsync();
        var soc = await BoardAsync("Social", "SOC", (_ann, BoardRole.Member));
        var zone = TimeZoneInfo.FindSystemTimeZoneById(Workspace.DefaultTimeZone);
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, zone).DateTime);
        await TicketAsync(soc, "To Do", due: today);
        await TicketAsync(soc, "To Do", due: today.AddDays(-1));

        Assert.Equal(1, N(Assert.Single(await Overview(_ann)), "overdue"));
    }

    [Fact]
    public async Task Only_live_boards_I_can_see()
    {
        await SetUpAsync();
        await BoardAsync("Website", "WEB", (_ann, BoardRole.Member));
        await BoardAsync("Secret", "SEC");
        var old = await BoardAsync("Old", "OLD", (_ann, BoardRole.Member));
        var db = NewContext();
        db.Boards.Single(b => b.Id == old.Id).IsArchived = true;
        await db.SaveChangesAsync();

        Assert.Equal(["Website"], (await Overview(_ann)).Select(b => b.GetProperty("name").GetString()));
        Assert.Equal(["Secret", "Website"], (await Overview(_admin)).Select(b => b.GetProperty("name").GetString()));
        Assert.Empty(await Overview(_bob));
        Assert.Equal(HttpStatusCode.Unauthorized, (await Api.CreateClient().GetAsync("/api/boards/overview")).StatusCode);
    }
}
