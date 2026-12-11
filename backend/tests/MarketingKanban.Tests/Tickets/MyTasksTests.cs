using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;
using MarketingKanban.Tests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;

namespace MarketingKanban.Tests.Tickets;

/// <summary>business-rules#My tasks (#34).</summary>
[Collection(DatabaseCollection.Name)]
public class MyTasksTests(PostgresFixture fixture) : DatabaseTestBase(fixture)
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

    private async Task<Guid> TicketAsync(Board board, string title, string? due = null, string column = "To Do", User? assignee = null)
    {
        var columnId = board.Columns.Single(c => c.Name == column).Id;
        var t = await Json(await As(_admin).PostAsJsonAsync($"/api/boards/{board.Id}/tickets", new { columnId, title, dueDate = due }));
        var id = t.GetProperty("id").GetGuid();
        await As(_admin).PostAsJsonAsync($"/api/boards/{board.Id}/tickets/{id}/assignees", new { userId = (assignee ?? _ann).Id });
        return id;
    }

    private async Task<JsonElement> Mine(User user)
    {
        var r = await As(user).GetAsync("/api/me/tasks");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return await Json(r);
    }

    private static string[] Titles(JsonElement tasks) =>
        tasks.GetProperty("tickets").EnumerateArray().Select(t => t.GetProperty("title").GetString()!).ToArray();

    [Fact]
    public async Task Open_tickets_assigned_to_me_soonest_first_undated_last()
    {
        await SetUpAsync();
        var soc = await BoardAsync("Social", "SOC", (_ann, BoardRole.Member), (_bob, BoardRole.Member));
        var web = await BoardAsync("Website", "WEB", (_ann, BoardRole.Admin));
        await TicketAsync(soc, "No date");
        await TicketAsync(soc, "Friday", "2026-12-18");
        await TicketAsync(web, "Monday", "2026-12-14", column: "In Progress");
        await TicketAsync(soc, "Backlog idea", column: "Backlog");
        await TicketAsync(soc, "Finished", "2026-12-10", column: "Done");
        await TicketAsync(soc, "Bob's", "2026-12-12", assignee: _bob);
        var archived = await TicketAsync(soc, "Archived", "2026-12-12");
        await As(_admin).PostAsync($"/api/boards/{soc.Id}/tickets/{archived}/archive", null);

        var mine = await Mine(_ann);

        Assert.Equal(["Monday", "Friday", "No date", "Backlog idea"], Titles(mine)); // undated: by board, then number
        var boards = mine.GetProperty("boards").EnumerateArray().ToList();
        Assert.Equal(["Social", "Website"], boards.Select(b => b.GetProperty("name").GetString()));
        Assert.All(boards, b => Assert.True(b.GetProperty("canEdit").GetBoolean()));
        Assert.Equal(["Backlog", "To Do", "In Progress", "Review", "Done"],
            boards[0].GetProperty("columns").EnumerateArray().Select(c => c.GetProperty("name").GetString()));
        Assert.Equal(["Bob's"], Titles(await Mine(_bob)));
    }

    [Fact]
    public async Task Only_boards_I_can_see_and_not_archived_ones()
    {
        await SetUpAsync();
        var soc = await BoardAsync("Social", "SOC", (_ann, BoardRole.Member));
        var secret = await BoardAsync("Secret", "SEC");
        var old = await BoardAsync("Old", "OLD", (_ann, BoardRole.Member));
        await TicketAsync(soc, "Visible");
        await TicketAsync(old, "On an archived board");
        // An assignee row on a board Ann can't see (left behind by hand: the app removes it when someone leaves).
        var hidden = await TicketAsync(secret, "Hidden", assignee: _admin);
        var db = NewContext();
        db.TicketAssignees.Add(new TicketAssignee { TicketId = hidden, UserId = _ann.Id, AssignedAt = DateTimeOffset.UtcNow });
        db.Boards.Single(b => b.Id == old.Id).IsArchived = true;
        await db.SaveChangesAsync();

        var mine = await Mine(_ann);

        Assert.Equal(["Visible"], Titles(mine));
        Assert.Equal(["Social"], mine.GetProperty("boards").EnumerateArray().Select(b => b.GetProperty("name").GetString()));
        Assert.Equal(HttpStatusCode.Unauthorized, (await Api.CreateClient().GetAsync("/api/me/tasks")).StatusCode);
    }

    [Fact]
    public async Task Nothing_assigned_is_an_empty_list()
    {
        await SetUpAsync();
        var mine = await Mine(_bob);
        Assert.Empty(mine.GetProperty("tickets").EnumerateArray());
        Assert.Empty(mine.GetProperty("boards").EnumerateArray());
    }
}
