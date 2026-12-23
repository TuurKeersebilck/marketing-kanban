using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MarketingKanban.Application.Abstractions;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;
using MarketingKanban.Tests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace MarketingKanban.Tests.Recurring;

/// <summary>business-rules#Recurring tickets: templates on a board.</summary>
[Collection(DatabaseCollection.Name)]
public class RecurringTaskTests(PostgresFixture fixture) : DatabaseTestBase(fixture)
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

    private static async Task<string?> Code(HttpResponseMessage r) => (await Json(r)).GetProperty("code").GetString();

    private User _boardAdmin = null!, _member = null!, _colleague = null!, _outsider = null!;
    private Board _board = null!, _other = null!;
    private Guid _todo, _label, _otherLabel;

    private async Task SetUpAsync()
    {
        _boardAdmin = await TestUsers.AddAsync(NewContext(), "boardadmin@example.test");
        _member = await TestUsers.AddAsync(NewContext(), "member@example.test");
        _colleague = await TestUsers.AddAsync(NewContext(), "colleague@example.test");
        _outsider = await TestUsers.AddAsync(NewContext(), "outsider@example.test");
        _board = await AddBoardAsync("SOC", _member, _colleague);
        _other = await AddBoardAsync("HR", _outsider);
        _todo = await NewContext().Columns.Where(c => c.BoardId == _board.Id && c.Name == "To Do").Select(c => c.Id).SingleAsync();
        _label = await AddLabelAsync(_board);
        _otherLabel = await AddLabelAsync(_other);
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

    private async Task<Guid> AddLabelAsync(Board board)
    {
        var label = new Label { Id = Guid.NewGuid(), BoardId = board.Id, Name = "Social " + board.Prefix, Color = LabelColor.Blue };
        var db = NewContext();
        db.Labels.Add(label);
        await db.SaveChangesAsync();
        return label.Id;
    }

    private object Weekly(string start = "2026-12-01", object? over = null) => Merge(new Dictionary<string, object?>
    {
        ["title"] = "Weekly report", ["description"] = "<p>Numbers <script>alert(1)</script>please</p>", ["columnId"] = _todo,
        ["priority"] = "High", ["assigneeIds"] = new[] { _colleague.Id }, ["labelIds"] = new[] { _label },
        ["frequency"] = "Weekly", ["interval"] = 1, ["weekdays"] = new[] { "Monday", "Thursday" }, ["startDate"] = start,
    }, over);

    private static Dictionary<string, object?> Merge(Dictionary<string, object?> body, object? over)
    {
        if (over is not null)
            foreach (var p in over.GetType().GetProperties())
                body[p.Name] = p.GetValue(over);
        return body;
    }

    private string Url(Board? board = null) => $"/api/boards/{(board ?? _board).Id}/recurring";

    [Fact]
    public async Task A_member_creates_a_template_and_everyone_on_the_board_sees_it()
    {
        await SetUpAsync();

        var created = await As(_member).PostAsJsonAsync(Url(), Weekly());

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var list = await Json(await As(_colleague).GetAsync(Url()));
        var t = Assert.Single(list.EnumerateArray());
        Assert.Equal("Weekly report", t.GetProperty("title").GetString());
        Assert.Equal("<p>Numbers please</p>", t.GetProperty("description").GetString()); // sanitized
        Assert.Equal("High", t.GetProperty("priority").GetString());
        Assert.Equal(new[] { "Monday", "Thursday" }, t.GetProperty("weekdays").EnumerateArray().Select(d => d.GetString()));
        Assert.Equal(_colleague.Id, t.GetProperty("assignees")[0].GetProperty("id").GetGuid());
        Assert.Equal(_label, t.GetProperty("labelIds")[0].GetGuid());
        // The start (1 Dec) is past: the next one is the first Monday or Thursday from today (Fri 11 Dec).
        Assert.Equal("2026-12-14", t.GetProperty("nextRunDate").GetString());
        Assert.False(t.GetProperty("isPaused").GetBoolean());
    }

    [Fact]
    public async Task Starting_today_runs_today_and_fields_another_rhythm_doesnt_use_are_dropped()
    {
        await SetUpAsync();

        var daily = await Json(await As(_member).PostAsJsonAsync(Url(), Weekly("2026-12-11", new { frequency = "Daily", monthDay = 3 })));
        var monthly = await Json(await As(_member).PostAsJsonAsync(Url(), Weekly("2026-12-11", new { frequency = "Monthly", monthDay = 31 })));

        Assert.Equal("2026-12-11", daily.GetProperty("nextRunDate").GetString());
        Assert.Empty(daily.GetProperty("weekdays").EnumerateArray());
        Assert.Equal(JsonValueKind.Null, daily.GetProperty("monthDay").ValueKind);
        Assert.Equal("2026-12-31", monthly.GetProperty("nextRunDate").GetString());
    }

    [Fact]
    public async Task Invalid_templates_are_refused_with_the_field()
    {
        await SetUpAsync();

        async Task<string[]> Fields(object body)
        {
            var r = await As(_member).PostAsJsonAsync(Url(), body);
            Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
            return (await Json(r)).GetProperty("errors").EnumerateObject().Select(p => p.Name).ToArray();
        }

        Assert.Contains("weekdays", await Fields(Weekly(over: new { weekdays = Array.Empty<string>() })));
        Assert.Contains("monthDay", await Fields(Weekly(over: new { frequency = "Monthly", monthDay = (int?)null })));
        Assert.Contains("interval", await Fields(Weekly(over: new { interval = 0 })));
        Assert.Contains("endDate", await Fields(Weekly(over: new { endDate = "2026-11-30" })));
        Assert.Contains("title", await Fields(Weekly(over: new { title = "  " })));
        Assert.Empty(NewContext().RecurringTasks);
    }

    [Fact]
    public async Task Columns_labels_and_people_must_belong_to_the_board()
    {
        await SetUpAsync();
        var otherColumn = await NewContext().Columns.Where(c => c.BoardId == _other.Id).Select(c => c.Id).FirstAsync();

        Assert.Equal("COLUMN_NOT_FOUND", await Code(await As(_member).PostAsJsonAsync(Url(), Weekly(over: new { columnId = otherColumn }))));
        Assert.Equal("LABEL_NOT_FOUND", await Code(await As(_member).PostAsJsonAsync(Url(), Weekly(over: new { labelIds = new[] { _otherLabel } }))));
        Assert.Equal("ASSIGNEE_NOT_ALLOWED", await Code(await As(_member).PostAsJsonAsync(Url(), Weekly(over: new { assigneeIds = new[] { _outsider.Id } }))));
        Assert.Empty(NewContext().RecurringTasks);
    }

    [Fact]
    public async Task Editing_changes_the_template_and_works_out_the_next_run_again()
    {
        await SetUpAsync();
        var id = (await Json(await As(_member).PostAsJsonAsync(Url(), Weekly()))).GetProperty("id").GetGuid();

        var edited = await As(_member).PutAsJsonAsync($"{Url()}/{id}", Weekly(over: new
        {
            title = "Monthly report", frequency = "Monthly", monthDay = 15, assigneeIds = new[] { _member.Id }, labelIds = Array.Empty<Guid>(),
        }));

        Assert.Equal(HttpStatusCode.OK, edited.StatusCode);
        var t = await Json(edited);
        Assert.Equal("Monthly report", t.GetProperty("title").GetString());
        Assert.Equal("2026-12-15", t.GetProperty("nextRunDate").GetString());
        Assert.Equal(_member.Id, Assert.Single(t.GetProperty("assignees").EnumerateArray()).GetProperty("id").GetGuid());
        Assert.Empty(t.GetProperty("labelIds").EnumerateArray());
        Assert.Single(NewContext().RecurringTaskAssignees);
    }

    [Fact]
    public async Task Editing_only_the_content_keeps_the_next_run()
    {
        await SetUpAsync();
        var id = (await Json(await As(_member).PostAsJsonAsync(Url(), Weekly("2026-12-11", new { frequency = "Daily" })))).GetProperty("id").GetGuid();
        // Today's ticket was created (#31 moves the next run on).
        var db = NewContext();
        db.RecurringTasks.Single(r => r.Id == id).NextRunDate = new DateOnly(2026, 12, 12);
        await db.SaveChangesAsync();

        var edited = await Json(await As(_member).PutAsJsonAsync($"{Url()}/{id}", Weekly("2026-12-11", new { frequency = "Daily", title = "Typo fixed" })));
        Assert.Equal("2026-12-12", edited.GetProperty("nextRunDate").GetString());

        var resumed = await As(_member).PostAsync($"{Url()}/{id}/pause", null);
        resumed = await As(_member).PostAsync($"{Url()}/{id}/resume", null);
        Assert.Equal("2026-12-12", (await Json(resumed)).GetProperty("nextRunDate").GetString()); // a future next run stays
    }

    [Fact]
    public async Task A_disabled_assignee_doesnt_block_saving_but_cant_be_added()
    {
        await SetUpAsync();
        var id = (await Json(await As(_member).PostAsJsonAsync(Url(), Weekly()))).GetProperty("id").GetGuid();
        var db = NewContext();
        db.Users.Single(u => u.Id == _colleague.Id).IsDisabled = true;
        await db.SaveChangesAsync();

        var edited = await As(_member).PutAsJsonAsync($"{Url()}/{id}", Weekly(over: new { title = "Renamed" }));
        Assert.Equal(HttpStatusCode.OK, edited.StatusCode);

        var created = await As(_member).PostAsJsonAsync(Url(), Weekly());
        Assert.Equal("ASSIGNEE_NOT_ALLOWED", await Code(created));
    }

    [Fact]
    public async Task Pausing_stops_it_and_resuming_continues_from_today()
    {
        await SetUpAsync();
        var id = (await Json(await As(_member).PostAsJsonAsync(Url(), Weekly()))).GetProperty("id").GetGuid();

        var paused = await Json(await As(_member).PostAsync($"{Url()}/{id}/pause", null));
        Assert.True(paused.GetProperty("isPaused").GetBoolean());

        _time.Advance(TimeSpan.FromDays(10)); // Mon 21 Dec
        var resumed = await Json(await As(_member).PostAsync($"{Url()}/{id}/resume", null));

        Assert.False(resumed.GetProperty("isPaused").GetBoolean());
        Assert.Equal("2026-12-21", resumed.GetProperty("nextRunDate").GetString()); // 14, 17 and 18 Dec are skipped, not caught up
    }

    [Fact]
    public async Task An_ended_rule_has_no_next_run()
    {
        await SetUpAsync();

        var t = await Json(await As(_member).PostAsJsonAsync(Url(), Weekly("2026-11-01", new { endDate = "2026-12-10" })));

        Assert.Equal(JsonValueKind.Null, t.GetProperty("nextRunDate").ValueKind);
    }

    [Fact]
    public async Task Deleting_removes_the_template_only_where_it_belongs()
    {
        await SetUpAsync();
        var id = (await Json(await As(_member).PostAsJsonAsync(Url(), Weekly()))).GetProperty("id").GetGuid();

        Assert.Equal("RECURRING_TASK_NOT_FOUND", await Code(await As(_boardAdmin).DeleteAsync($"{Url(_other)}/{id}")));
        Assert.Equal("RECURRING_TASK_NOT_FOUND", await Code(await As(_boardAdmin).PutAsJsonAsync($"{Url(_other)}/{id}", Weekly())));
        Assert.Equal(HttpStatusCode.NoContent, (await As(_member).DeleteAsync($"{Url()}/{id}")).StatusCode);

        Assert.Empty(NewContext().RecurringTasks);
        Assert.Equal(HttpStatusCode.NotFound, (await As(_member).DeleteAsync($"{Url()}/{id}")).StatusCode);

        await DeleteForGoodAsync(As(_boardAdmin), id);
        Assert.Empty(NewContext().RecurringTasks.WithDeleted());
        Assert.Empty(NewContext().RecurringTaskAssignees);
    }

    [Fact]
    public async Task Outsiders_get_nothing_and_archived_boards_are_read_only()
    {
        await SetUpAsync();
        await As(_member).PostAsJsonAsync(Url(), Weekly());

        Assert.Equal("BOARD_NOT_FOUND", await Code(await As(_outsider).GetAsync(Url())));
        Assert.Equal("BOARD_NOT_FOUND", await Code(await As(_outsider).PostAsJsonAsync(Url(), Weekly())));

        var db = NewContext();
        db.Boards.Single(b => b.Id == _board.Id).IsArchived = true;
        await db.SaveChangesAsync();
        Assert.Equal(HttpStatusCode.OK, (await As(_member).GetAsync(Url())).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await As(_member).PostAsJsonAsync(Url(), Weekly())).StatusCode);
    }

    [Fact]
    public async Task A_used_column_cant_be_deleted_a_deleted_label_leaves_and_a_leaver_is_unassigned()
    {
        await SetUpAsync();
        var id = (await Json(await As(_member).PostAsJsonAsync(Url(), Weekly(over: new { assigneeIds = new[] { _colleague.Id, _member.Id } }))))
            .GetProperty("id").GetGuid();

        var column = await As(_boardAdmin).DeleteAsync($"/api/boards/{_board.Id}/columns/{_todo}");
        Assert.Equal(HttpStatusCode.Conflict, column.StatusCode);
        Assert.Equal("COLUMN_HAS_RECURRING_TICKETS", await Code(column));

        Assert.True((await As(_boardAdmin).DeleteAsync($"/api/boards/{_board.Id}/labels/{_label}")).IsSuccessStatusCode);
        Assert.True((await As(_boardAdmin).DeleteAsync($"/api/boards/{_board.Id}/members/{_colleague.Id}")).IsSuccessStatusCode);

        var t = Assert.Single((await Json(await As(_member).GetAsync(Url()))).EnumerateArray());
        Assert.Equal(id, t.GetProperty("id").GetGuid());
        Assert.Empty(t.GetProperty("labelIds").EnumerateArray());
        Assert.Equal(_member.Id, Assert.Single(t.GetProperty("assignees").EnumerateArray()).GetProperty("id").GetGuid());
    }
}
