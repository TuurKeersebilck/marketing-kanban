using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;
using MarketingKanban.Tests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;

namespace MarketingKanban.Tests.Tickets;

/// <summary>business-rules#Calendar (#256): the calendar of all boards, and dragging a ticket to another day.</summary>
[Collection(DatabaseCollection.Name)]
public class CalendarTests(PostgresFixture fixture) : DatabaseTestBase(fixture)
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
    private HttpClient As(User user) => (_api ??= CreateApi(cs => new Factory(cs))).CreateClient().As(user.Id);

    private static async Task<JsonElement> Ok(HttpResponseMessage r)
    {
        var text = await r.Content.ReadAsStringAsync();
        Assert.True(r.IsSuccessStatusCode, $"{(int)r.StatusCode} {text}");
        return JsonDocument.Parse(text).RootElement;
    }

    private static async Task Refused(HttpStatusCode status, string code, HttpResponseMessage r)
    {
        Assert.Equal(status, r.StatusCode);
        Assert.Equal(code, JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.GetProperty("code").GetString());
    }

    private User _admin = null!, _ann = null!, _bob = null!, _carl = null!;
    private Board _soc = null!, _web = null!;

    /// <summary>Ann is on both boards, Bob only on Social, Carl on none.</summary>
    private async Task SetUpAsync()
    {
        _admin = await TestUsers.AddAsync(NewContext(), "admin@example.test", WorkspaceRole.Admin);
        _ann = await TestUsers.AddAsync(NewContext(), "ann@example.test");
        _bob = await TestUsers.AddAsync(NewContext(), "bob@example.test");
        _carl = await TestUsers.AddAsync(NewContext(), "carl@example.test");
        _soc = await BoardAsync("Social", "SOC", _ann, _bob);
        _web = await BoardAsync("Website", "WEB", _ann);
    }

    private async Task<Board> BoardAsync(string name, string prefix, params User[] members)
    {
        var board = new Board { Id = Guid.NewGuid(), Name = name, Prefix = prefix, CreatedAt = DateTimeOffset.UtcNow };
        foreach (var (column, category, position) in Column.Defaults)
            board.Columns.Add(new Column { Id = Guid.NewGuid(), Name = column, Category = category, Position = position });
        foreach (var user in members)
            board.Members.Add(new BoardMember { UserId = user.Id, Role = BoardRole.Member, AddedAt = DateTimeOffset.UtcNow });
        var db = NewContext();
        db.Boards.Add(board);
        await db.SaveChangesAsync();
        return board;
    }

    private async Task<Guid> Add(Board board, string title, string? due = "2027-01-15", string column = "To Do") =>
        (await Ok(await As(_admin).PostAsJsonAsync($"/api/boards/{board.Id}/tickets",
            new { columnId = board.Columns.Single(c => c.Name == column).Id, title, dueDate = due }))).GetProperty("id").GetGuid();

    private async Task<JsonElement> January(User user, string extra = "") =>
        await Ok(await As(user).GetAsync($"/api/calendar?from=2026-12-28&to=2027-01-31{extra}"));

    private static string[] Names(JsonElement calendar, string list, string property) =>
        calendar.GetProperty(list).EnumerateArray().Select(t => t.GetProperty(property).GetString()!).ToArray();

    private static string[] Titles(JsonElement calendar) => Names(calendar, "tickets", "title");

    private Task<HttpResponseMessage> Move(User user, Guid ticket, string from, string to, Board? board = null) =>
        As(user).PutAsJsonAsync($"/api/boards/{(board ?? _soc).Id}/tickets/{ticket}/due-date", new { from, to });

    // ---- what is on it

    [Fact]
    public async Task Tickets_due_in_the_period_first_and_last_day_included_soonest_first()
    {
        await SetUpAsync();
        await Add(_web, "Last day", "2027-01-31");
        await Add(_soc, "First day", "2026-12-28");
        await Add(_soc, "Day before", "2026-12-27");
        await Add(_soc, "Day after", "2027-02-01");
        await Add(_soc, "No date", null);
        await Add(_web, "Website", "2027-01-15");
        await Add(_soc, "Done", "2027-01-15", "Done");
        await Add(_soc, "Idea", "2027-01-15", "Backlog");
        var archived = await Add(_soc, "Archived", "2027-01-15");
        await Ok(await As(_admin).PostAsync($"/api/boards/{_soc.Id}/tickets/{archived}/archive", null));

        var calendar = await January(_ann);

        Assert.Equal(["First day", "Done", "Idea", "Website", "Last day"], Titles(calendar)); // one day: by board, then number
        Assert.Equal(["Social", "Website"], Names(calendar, "boards", "name"));
        var social = calendar.GetProperty("boards")[0];
        Assert.True(social.GetProperty("canEdit").GetBoolean());
        Assert.Equal(["Backlog", "To Do", "In Progress", "Review", "Done"], social.GetProperty("columns").EnumerateArray().Select(c => c.GetProperty("name").GetString()));
    }

    [Fact]
    public async Task Only_boards_the_caller_can_see_and_not_archived_ones_and_only_people_from_those()
    {
        await SetUpAsync();
        var old = await BoardAsync("Old", "OLD", _bob);
        await Add(_soc, "Social");
        await Add(_web, "Website");
        await Add(old, "On an archived board");
        await NewContext().Boards.Where(b => b.Id == old.Id).ExecuteUpdateAsync(s => s.SetProperty(b => b.IsArchived, true));

        var bob = await January(_bob);
        Assert.Equal(["Social"], Titles(bob));
        Assert.Equal(["Social"], Names(bob, "boards", "name"));
        Assert.Equal(new[] { _admin.Id, _ann.Id, _bob.Id }.Order(), People(bob)); // Carl is on none of his boards
        Assert.Equal(["Social", "Website"], Titles(await January(_admin)));

        var carl = await January(_carl);
        foreach (var list in new[] { "tickets", "boards", "people" })
            Assert.Empty(carl.GetProperty(list).EnumerateArray()); // on no board: not even who the admins are
        Assert.Equal(HttpStatusCode.Unauthorized, (await _api!.CreateClient().GetAsync("/api/calendar?from=2027-01-01&to=2027-01-31")).StatusCode);
    }

    private static IEnumerable<Guid> People(JsonElement calendar) =>
        calendar.GetProperty("people").EnumerateArray().Select(p => p.GetProperty("id").GetGuid()).Order();

    [Fact]
    public async Task The_people_are_the_same_every_month_with_a_disabled_one_who_still_has_a_dated_ticket()
    {
        await SetUpAsync();
        var ticket = await Add(_soc, "Bob's", "2027-06-01");
        await Ok(await As(_admin).PostAsJsonAsync($"/api/boards/{_soc.Id}/tickets/{ticket}/assignees", new { userId = _bob.Id }));
        await NewContext().Users.Where(u => u.Id == _bob.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.IsDisabled, true));

        Assert.Equal(new[] { _admin.Id, _ann.Id, _bob.Id }.Order(), People(await January(_ann)));
        await Ok(await As(_admin).PostAsync($"/api/boards/{_soc.Id}/tickets/{ticket}/archive", null));
        Assert.Equal(new[] { _admin.Id, _ann.Id }.Order(), People(await January(_ann)));
    }

    [Fact]
    public async Task Searching_finds_what_a_boards_search_box_finds_and_one_letter_leaves_nothing_out()
    {
        await SetUpAsync();
        await Add(_soc, "Invoice template");
        var talked = await Add(_web, "Newsletter");
        await Add(_soc, "Other");
        await Add(_soc, "Invoice of March", "2027-03-01");
        await Ok(await As(_ann).PostAsJsonAsync($"/api/boards/{_web.Id}/tickets/{talked}/comments", new { body = "<p>Wait for the <strong>invoice</strong></p>" }));

        Assert.Equal(["Invoice template", "Newsletter"], Titles(await January(_ann, "&q=invoice")));
        Assert.Equal(["Invoice template"], Titles(await January(_bob, "&q=invoice"))); // not on the website's board
        Assert.Equal(["Newsletter"], Titles(await January(_ann, "&q=web-1")));
        Assert.Empty(Titles(await January(_ann, "&q=nothing")));
        Assert.Equal(3, Titles(await January(_ann, "&q=i")).Length);
    }

    [Theory]
    [InlineData("")]
    [InlineData("?from=2027-01-01")]
    [InlineData("?to=2027-01-01")]
    [InlineData("?from=2027-01-02&to=2027-01-01")]
    [InlineData("?from=2027-01-01&to=2027-03-04")] // 63 days
    [InlineData("?from=2027-02-30&to=2027-03-04")]
    public async Task A_period_that_isnt_one_or_is_too_long_is_refused(string query)
    {
        await SetUpAsync();
        Assert.Equal(HttpStatusCode.BadRequest, (await As(_ann).GetAsync("/api/calendar" + query)).StatusCode);
        await Ok(await As(_ann).GetAsync("/api/calendar?from=2027-01-01&to=2027-03-03"));
        await Ok(await As(_ann).GetAsync("/api/calendar?from=2027-01-01&to=2027-01-01"));
    }

    // ---- dragging to another day

    [Fact]
    public async Task A_drag_changes_the_due_date_and_nothing_else_and_tells_the_watchers()
    {
        await SetUpAsync();
        var ticket = await Add(_soc, "Launch");
        await Ok(await As(_ann).PostAsJsonAsync($"/api/boards/{_soc.Id}/tickets/{ticket}/assignees", new { userId = _bob.Id }));
        var version = (await Ok(await As(_ann).GetAsync($"/api/boards/{_soc.Id}/tickets/{ticket}"))).GetProperty("version").GetUInt32();
        await Ok(await As(_ann).PutAsJsonAsync($"/api/boards/{_soc.Id}/tickets/{ticket}",
            new { title = "Launch", description = "<p>Text</p>", dueDate = "2027-01-15", priority = "High", version }));

        var moved = await Ok(await Move(_ann, ticket, "2027-01-15", "2027-02-01"));

        Assert.Equal("2027-02-01", moved.GetProperty("dueDate").GetString());
        Assert.Equal(("Launch", "<p>Text</p>", "High"),
            (moved.GetProperty("title").GetString(), moved.GetProperty("description").GetString(), moved.GetProperty("priority").GetString()));
        var activity = await NewContext().TicketActivity.SingleAsync(a => a.TicketId == ticket && a.Type == TicketActivityType.DueDateChanged);
        Assert.Equal((_ann.Id, "2027-01-15", "2027-02-01"), (activity.ActorId, activity.OldValue, activity.NewValue));
        var told = await NewContext().InboxItems.Where(i => i.TicketId == ticket && i.Event == NotificationEvent.DueDateChanged).ToListAsync();
        Assert.Contains(_bob.Id, told.Select(i => i.RecipientId));
        Assert.DoesNotContain(_ann.Id, told.Select(i => i.RecipientId));
    }

    [Fact]
    public async Task A_drag_from_a_date_it_no_longer_has_is_refused_and_so_are_archived_and_undated_tickets()
    {
        await SetUpAsync();
        var (ticket, archived, undated) = (await Add(_soc, "Moved"), await Add(_soc, "Archived"), await Add(_soc, "No date", null));
        await Ok(await Move(_bob, ticket, "2027-01-15", "2027-01-20"));
        await Ok(await As(_ann).PostAsync($"/api/boards/{_soc.Id}/tickets/{archived}/archive", null));

        await Refused(HttpStatusCode.Conflict, "DUE_DATE_CHANGED", await Move(_ann, ticket, "2027-01-15", "2027-01-16"));
        await Refused(HttpStatusCode.Conflict, "TICKET_ARCHIVED", await Move(_ann, archived, "2027-01-15", "2027-01-16"));
        await Refused(HttpStatusCode.Conflict, "DUE_DATE_CHANGED", await Move(_ann, undated, "2027-01-15", "2027-01-16"));
        Assert.Equal(HttpStatusCode.BadRequest, (await As(_ann).PutAsJsonAsync($"/api/boards/{_soc.Id}/tickets/{ticket}/due-date", new { to = "2027-01-16" })).StatusCode);

        var dates = await NewContext().Tickets.OrderBy(t => t.Number).Select(t => t.DueDate).ToListAsync();
        Assert.Equal([new DateOnly(2027, 1, 20), new DateOnly(2027, 1, 15), null], dates);
        Assert.Equal(1, await NewContext().TicketActivity.CountAsync(a => a.Type == TicketActivityType.DueDateChanged));
    }

    [Fact]
    public async Task Only_who_may_edit_tickets_on_that_board_drags_them()
    {
        await SetUpAsync();
        var ticket = await Add(_web, "Website");
        await Refused(HttpStatusCode.NotFound, "BOARD_NOT_FOUND", await Move(_bob, ticket, "2027-01-15", "2027-01-16", _web));
        await Refused(HttpStatusCode.NotFound, "TICKET_NOT_FOUND", await Move(_bob, ticket, "2027-01-15", "2027-01-16")); // through a board he is on
        await NewContext().Boards.Where(b => b.Id == _web.Id).ExecuteUpdateAsync(s => s.SetProperty(b => b.IsArchived, true));
        Assert.Equal(HttpStatusCode.Forbidden, (await Move(_ann, ticket, "2027-01-15", "2027-01-16", _web)).StatusCode);
        Assert.Equal(new DateOnly(2027, 1, 15), await NewContext().Tickets.Select(t => t.DueDate).SingleAsync());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_change_by_someone_else_at_that_moment_stays(bool sameField)
    {
        await SetUpAsync();
        var ticket = await Add(_soc, "Old title");

        var response = await WhileWaitingAsync(db => db.Tickets.Where(t => t.Id == ticket).ExecuteUpdateAsync(s => s.SetProperty(t => t.Title, "New title")),
            () => Move(_ann, ticket, "2027-01-15", "2027-01-16"),
            db => sameField ? db.Tickets.Where(t => t.Id == ticket).ExecuteUpdateAsync(s => s.SetProperty(t => t.DueDate, new DateOnly(2027, 1, 30))) : Task.CompletedTask);

        if (sameField) await Refused(HttpStatusCode.Conflict, "DUE_DATE_CHANGED", response);
        else await Ok(response);
        var now = await NewContext().Tickets.Select(t => new { t.Title, t.DueDate }).SingleAsync();
        Assert.Equal(("New title", new DateOnly(2027, 1, sameField ? 30 : 16)), (now.Title, now.DueDate));
    }
}
