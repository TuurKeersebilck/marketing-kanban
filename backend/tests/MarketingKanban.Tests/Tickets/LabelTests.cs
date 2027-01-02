using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MarketingKanban.Application.Abstractions;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;
using MarketingKanban.Tests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;

namespace MarketingKanban.Tests.Tickets;

[Collection(DatabaseCollection.Name)]
public class LabelTests(PostgresFixture fixture) : DatabaseTestBase(fixture)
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

    private User _admin = null!, _member = null!;
    private Board _board = null!, _other = null!;

    private async Task SetUpAsync()
    {
        _admin = await TestUsers.AddAsync(NewContext(), "boardadmin@example.test");
        _member = await TestUsers.AddAsync(NewContext(), "member@example.test");
        _board = await AddBoardAsync("SOC");
        _other = await AddBoardAsync("HR");
    }

    private async Task<Board> AddBoardAsync(string prefix)
    {
        var board = new Board { Id = Guid.NewGuid(), Name = prefix, Prefix = prefix, CreatedAt = DateTimeOffset.UtcNow };
        foreach (var (name, category, position) in Column.Defaults)
            board.Columns.Add(new Column { Id = Guid.NewGuid(), Name = name, Category = category, Position = position });
        board.Members.Add(new BoardMember { UserId = _admin.Id, Role = BoardRole.Admin, AddedAt = DateTimeOffset.UtcNow });
        board.Members.Add(new BoardMember { UserId = _member.Id, Role = BoardRole.Member, AddedAt = DateTimeOffset.UtcNow });
        var db = NewContext();
        db.Boards.Add(board);
        await db.SaveChangesAsync();
        return board;
    }

    private Task<HttpResponseMessage> CreateLabel(string name, string color = "Blue", Board? board = null, User? by = null) =>
        As(by ?? _admin).PostAsJsonAsync($"/api/boards/{(board ?? _board).Id}/labels", new { name, color });

    private async Task<Guid> LabelId(string name, Board? board = null) =>
        (await Json(await CreateLabel(name, board: board))).GetProperty("id").GetGuid();

    private async Task<Guid> AddTicket(string title)
    {
        var column = await NewContext().Columns.Where(c => c.BoardId == _board.Id && c.Name == "To Do").Select(c => c.Id).SingleAsync();
        var r = await As(_member).PostAsJsonAsync($"/api/boards/{_board.Id}/tickets", new { columnId = column, title });
        return (await Json(r)).GetProperty("id").GetGuid();
    }

    private Task<HttpResponseMessage> ApplyLabel(Guid ticket, Guid label) =>
        As(_member).PostAsJsonAsync($"/api/boards/{_board.Id}/tickets/{ticket}/labels", new { labelId = label });

    private static List<string?> Names(JsonElement ticket) =>
        ticket.GetProperty("labels").EnumerateArray().Select(l => l.GetProperty("name").GetString()).ToList();

    [Fact]
    public async Task Names_are_unique_per_board_ignoring_case_and_spaces_but_another_board_may_reuse_them()
    {
        await SetUpAsync();
        Assert.Equal(HttpStatusCode.Created, (await CreateLabel("Video")).StatusCode);

        var dup = await CreateLabel("  vIDEO ", "Red");
        var elsewhere = await CreateLabel("Video", board: _other);
        var rename = await As(_admin).PutAsJsonAsync($"/api/boards/{_board.Id}/labels/{await LabelId("Blog")}", new { name = "VIDEO", color = "Red" });
        var ownCase = await As(_admin).PutAsJsonAsync($"/api/boards/{_board.Id}/labels/{(await Json(await As(_member).GetAsync($"/api/boards/{_board.Id}/labels")))[1].GetProperty("id").GetGuid()}",
            new { name = "video", color = "Green" });

        Assert.Equal((HttpStatusCode.Conflict, "LABEL_NAME_TAKEN"), (dup.StatusCode, await Code(dup)));
        Assert.Equal(HttpStatusCode.Created, elsewhere.StatusCode);
        Assert.Equal((HttpStatusCode.Conflict, "LABEL_NAME_TAKEN"), (rename.StatusCode, await Code(rename)));
        Assert.Equal(HttpStatusCode.OK, ownCase.StatusCode); // renaming a label to its own name in another case
        Assert.Equal("video", (await Json(ownCase)).GetProperty("name").GetString());
    }

    [Fact]
    public async Task A_board_holds_at_most_the_label_limit()
    {
        await SetUpAsync();
        await using (var db = NewContext())
        {
            for (var i = 0; i < Label.MaxPerBoard - 1; i++)
                db.Labels.Add(new Label
                {
                    Id = Guid.NewGuid(), BoardId = _board.Id, Name = $"L{i}", NormalizedName = $"L{i}", Color = LabelColor.Blue,
                    CreatedAt = DateTimeOffset.UtcNow,
                });
            await db.SaveChangesAsync();
        }

        var last = await CreateLabel("Last", by: _member);
        var over = await CreateLabel("Over", by: _member);
        var elsewhere = await CreateLabel("Over", board: _other, by: _member);

        Assert.Equal(HttpStatusCode.Created, last.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, over.StatusCode);
        Assert.Equal("LABEL_LIMIT", await Code(over));
        Assert.Equal(HttpStatusCode.Created, elsewhere.StatusCode); // per board
    }

    [Fact]
    public async Task Parallel_creates_of_one_name_make_one_label()
    {
        await SetUpAsync();
        var responses = await Task.WhenAll(Enumerable.Range(0, 8).Select(i => CreateLabel(i % 2 == 0 ? "Launch" : "LAUNCH")));

        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Created);
        Assert.All(responses.Where(r => r.StatusCode != HttpStatusCode.Created), r => Assert.Equal(HttpStatusCode.Conflict, r.StatusCode));
        Assert.Equal(1, await NewContext().Labels.CountAsync(l => l.BoardId == _board.Id));
    }

    [Fact]
    public async Task Board_members_list_apply_and_create_labels_but_only_board_admins_change_or_delete_them()
    {
        await SetUpAsync();
        var byMember = await CreateLabel("Video", by: _member); // from the ticket's label picker (#92)
        var badColor = await CreateLabel("Photo", "Neon");
        var empty = await CreateLabel("   ");
        var tooLong = await CreateLabel(new string('x', Label.MaxNameLength + 1));

        Assert.Equal(HttpStatusCode.Created, byMember.StatusCode);
        var id = (await Json(byMember)).GetProperty("id").GetGuid();
        var rename = await As(_member).PutAsJsonAsync($"/api/boards/{_board.Id}/labels/{id}", new { name = "Film", color = "Red" });
        var delete = await As(_member).DeleteAsync($"/api/boards/{_board.Id}/labels/{id}");
        Assert.Equal(HttpStatusCode.Forbidden, rename.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, delete.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, badColor.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);
        Assert.Single((await Json(await As(_member).GetAsync($"/api/boards/{_board.Id}/labels"))).EnumerateArray());
    }

    [Fact]
    public async Task Creating_a_label_needs_the_board_and_refuses_a_duplicate_name_from_a_member_too()
    {
        await SetUpAsync();
        var outsider = await TestUsers.AddAsync(NewContext(), "outsider@example.test");
        Assert.Equal(HttpStatusCode.Created, (await CreateLabel("Video", by: _member)).StatusCode);

        var duplicate = await CreateLabel(" video ", "Red", by: _member);
        var notOnBoard = await CreateLabel("Photo", by: outsider);
        await using (var db = NewContext())
        {
            await db.Boards.Where(b => b.Id == _other.Id).ExecuteUpdateAsync(s => s.SetProperty(b => b.IsArchived, true));
        }
        var archived = await CreateLabel("Photo", board: _other, by: _member);

        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        Assert.Equal("LABEL_NAME_TAKEN", await Code(duplicate));
        Assert.Equal(HttpStatusCode.NotFound, notOnBoard.StatusCode); // a board they can't see doesn't exist for them
        Assert.Equal(HttpStatusCode.Forbidden, archived.StatusCode); // read-only until restored
        Assert.Single((await Json(await As(_member).GetAsync($"/api/boards/{_board.Id}/labels"))).EnumerateArray());
    }

    [Fact]
    public async Task Labels_are_added_by_name_order_logged_once_and_removed()
    {
        await SetUpAsync();
        var video = await LabelId("Video");
        var blog = await LabelId("blog");
        var t = await AddTicket("t");

        await ApplyLabel(t, video);
        await ApplyLabel(t, blog);
        var twice = await Json(await ApplyLabel(t, video));
        var removed = await Json(await As(_member).DeleteAsync($"/api/boards/{_board.Id}/tickets/{t}/labels/{video}"));

        Assert.Equal(["blog", "Video"], Names(twice));
        Assert.Equal(["blog"], Names(removed));
        var activity = await NewContext().TicketActivity.Where(a => a.TicketId == t && a.Type != TicketActivityType.Created)
            .OrderBy(a => a.CreatedAt).ThenBy(a => a.Step).Select(a => new { a.Type, a.OldValue, a.NewValue }).ToListAsync();
        Assert.Equal([(TicketActivityType.LabelAdded, (string?)null, (string?)"Video"), (TicketActivityType.LabelAdded, null, "blog"),
            (TicketActivityType.LabelRemoved, "Video", null)], activity.Select(a => (a.Type, a.OldValue, a.NewValue)));
    }

    [Fact]
    public async Task A_label_of_another_board_is_refused_and_never_applied()
    {
        await SetUpAsync();
        var foreign = await LabelId("Payroll", _other);
        var t = await AddTicket("t");

        var r = await ApplyLabel(t, foreign);

        Assert.Equal((HttpStatusCode.NotFound, "LABEL_NOT_FOUND"), (r.StatusCode, await Code(r)));
        Assert.False(await NewContext().TicketLabels.AnyAsync(tl => tl.TicketId == t));
    }

    [Fact]
    public async Task Deleting_a_label_removes_it_from_its_tickets_with_activity_and_renaming_shows_everywhere()
    {
        await SetUpAsync();
        var video = await LabelId("Video");
        var keep = await LabelId("Blog");
        var a = await AddTicket("a");
        var b = await AddTicket("b");
        await ApplyLabel(a, video);
        await ApplyLabel(b, video);
        await ApplyLabel(b, keep);

        await As(_admin).PutAsJsonAsync($"/api/boards/{_board.Id}/labels/{keep}", new { name = "Articles", color = "Green" });
        Assert.Equal(HttpStatusCode.NoContent, (await As(_admin).DeleteAsync($"/api/boards/{_board.Id}/labels/{video}")).StatusCode);

        var ticketB = await Json(await As(_member).GetAsync($"/api/boards/{_board.Id}/tickets/{b}"));
        Assert.Equal(["Articles"], Names(ticketB));
        Assert.Equal("Green", ticketB.GetProperty("labels")[0].GetProperty("color").GetString());
        Assert.False(await NewContext().TicketLabels.AnyAsync(tl => tl.LabelId == video));
        Assert.Equal(2, await NewContext().TicketActivity.CountAsync(x => x.Type == TicketActivityType.LabelRemoved && x.OldValue == "Video"));
    }

    [Fact]
    public async Task A_label_deleted_at_that_moment_doesnt_go_on_a_ticket()
    {
        await SetUpAsync();
        var label = await LabelId("Video");
        var ticket = await AddTicket("Launch");

        var response = await WhileWaitingForBoardAsync(_board.Id, () => ApplyLabel(ticket, label),
            db => db.Labels.Where(l => l.Id == label).MarkDeletedAsync(DateTimeOffset.UtcNow, CancellationToken.None));

        Assert.Equal((HttpStatusCode.NotFound, "LABEL_NOT_FOUND"), (response.StatusCode, await Code(response)));
        Assert.Empty(await NewContext().TicketLabels.WithDeleted().ToListAsync()); // so putting the label back doesn't add it after all
        Assert.False(await NewContext().TicketActivity.AnyAsync(a => a.Type == TicketActivityType.LabelAdded));
    }

    [Fact]
    public async Task Deleting_a_label_while_its_tickets_are_deleted_works_and_logs_it_on_the_ones_that_can_come_back()
    {
        await SetUpAsync();
        var label = await LabelId("Video");
        var (deleted, goneForGood) = (await AddTicket("Launch"), await AddTicket("Newsletter"));
        await ApplyLabel(deleted, label);
        await ApplyLabel(goneForGood, label);

        var response = await WhileWaitingForBoardAsync(_board.Id, () => As(_admin).DeleteAsync($"/api/boards/{_board.Id}/labels/{label}"), async db =>
        {
            await db.Tickets.Where(t => t.Id == deleted).MarkDeletedAsync(DateTimeOffset.UtcNow, CancellationToken.None);
            await db.Tickets.Where(t => t.Id == goneForGood).ExecuteDeleteAsync();
        });

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode); // no error over a line on a ticket that isn't there anymore
        Assert.Equal([deleted], await NewContext().TicketActivity.WithDeleted().Where(a => a.Type == TicketActivityType.LabelRemoved).Select(a => a.TicketId).ToListAsync());
    }

    [Fact]
    public async Task Deleting_a_ticket_removes_its_labels_but_keeps_the_label()
    {
        await SetUpAsync();
        var video = await LabelId("Video");
        var t = await AddTicket("t");
        await ApplyLabel(t, video);

        await As(_member).DeleteAsync($"/api/boards/{_board.Id}/tickets/{t}");
        await DeleteForGoodAsync(As(_admin), t);

        Assert.False(await NewContext().TicketLabels.AnyAsync(tl => tl.TicketId == t));
        Assert.True(await NewContext().Labels.AnyAsync(l => l.Id == video));
    }

    [Fact]
    public async Task Deleting_a_label_on_an_archived_ticket_doesnt_move_it_on_the_archived_list()
    {
        await SetUpAsync();
        var older = await AddTicket("older");
        var newer = await AddTicket("newer");
        var temp = await LabelId("Temp");
        Assert.Equal(HttpStatusCode.OK, (await ApplyLabel(older, temp)).StatusCode);
        await As(_member).PostAsync($"/api/boards/{_board.Id}/tickets/{older}/archive", null);
        await As(_member).PostAsync($"/api/boards/{_board.Id}/tickets/{newer}/archive", null);
        var archivedAt = await NewContext().Tickets.Where(t => t.Id == older).Select(t => t.ArchivedAt).SingleAsync();

        await As(_admin).DeleteAsync($"/api/boards/{_board.Id}/labels/{temp}"); // moves the ticket's UpdatedAt
        var list = await Json(await As(_member).GetAsync($"/api/boards/{_board.Id}/tickets?archived=true"));

        Assert.Equal(["newer", "older"], list.EnumerateArray().Select(t => t.GetProperty("title").GetString()));
        Assert.Equal(archivedAt, list[1].GetProperty("archivedAt").GetDateTimeOffset());
        var restored = await Json(await As(_member).PostAsync($"/api/boards/{_board.Id}/tickets/{older}/restore", null));
        Assert.Equal(JsonValueKind.Null, restored.GetProperty("archivedAt").ValueKind);
    }
}
