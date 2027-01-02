using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using MarketingKanban.Application.Abstractions;
using MarketingKanban.Application.Activity;
using MarketingKanban.Application.Boards;
using MarketingKanban.Application.Deletions;
using MarketingKanban.Application.Realtime;
using MarketingKanban.Application.Recurring;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;
using MarketingKanban.Tests.Infrastructure;
using MarketingKanban.Tests.Recurring;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace MarketingKanban.Tests.Boards;

/// <summary>The board's Activity page (#232): what is written down, who sees it, how it is filtered and paged.</summary>
[Collection(DatabaseCollection.Name)]
public class BoardActivityTests(PostgresFixture fixture) : DatabaseTestBase(fixture)
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 14, 9, 0, 0, TimeSpan.Zero)); // a Monday

    private sealed class Factory(string cs, TimeProvider time) : ApiFactory(cs)
    {
        public RecurringTicketGeneratorTests.RecordingBoardEvents Events { get; } = new();

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureServices(services =>
            {
                services.AddTestAuthentication();
                services.AddSingleton(time);
                services.AddSingleton<IBoardEvents>(Events);
            });
        }
    }

    private Factory? _api;
    private Factory Api => _api ??= CreateApi(cs => new Factory(cs, _time));
    private HttpClient As(User user) => Api.CreateClient().As(user.Id);

    private static async Task<JsonElement> Json(HttpResponseMessage r) => JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement;
    /// <summary>The clock moves after every request, or lines of two of them would share their time and have no order.</summary>
    private async Task<JsonElement> Ok(Task<HttpResponseMessage> request)
    {
        var r = await request;
        Assert.True(r.IsSuccessStatusCode, $"{r.RequestMessage!.Method} {r.RequestMessage.RequestUri}: {r.StatusCode} {await r.Content.ReadAsStringAsync()}");
        _time.Advance(TimeSpan.FromSeconds(1));
        return r.StatusCode == HttpStatusCode.NoContent ? default : await Json(r);
    }

    private User _admin = null!, _member = null!, _outsider = null!, _owner = null!;
    private Guid _id;
    private string Url => $"/api/boards/{_id}";

    /// <summary>A board made in the app, with a member on it. What that logged is taken away: tests start with an empty tab.</summary>
    private async Task SetUpAsync(bool clean = true)
    {
        _admin = await TestUsers.AddAsync(NewContext(), "anna@example.test");
        _member = await TestUsers.AddAsync(NewContext(), "ben@example.test");
        _outsider = await TestUsers.AddAsync(NewContext(), "outsider@example.test");
        _owner = await TestUsers.AddAsync(NewContext(), "owner@example.test", WorkspaceRole.Admin);
        _id = (await Ok(As(_owner).PostAsJsonAsync("/api/boards", new { name = "Social", prefix = "SOC" }))).GetProperty("id").GetGuid();
        await Ok(As(_owner).PostAsJsonAsync($"{Url}/invites", new { email = _admin.Email, role = "Admin" }));
        await Ok(As(_admin).PostAsJsonAsync($"{Url}/invites", new { email = _member.Email, role = "Member" }));
        if (clean)
            await Forget();
    }
    private async Task Forget()
    {
        _time.Advance(TimeSpan.FromMinutes(1));
        await NewContext().BoardActivity.ExecuteDeleteAsync();
        await NewContext().TicketActivity.ExecuteDeleteAsync();
        Api.Events.BoardsChanged.Clear();
    }

    private async Task<List<JsonElement>> Lines(string query = "", User? by = null) =>
        [.. (await Ok(As(by ?? _admin).GetAsync($"{Url}/activity{query}"))).EnumerateArray()];

    /// <summary>"anna: Label Changed Color Video [Blue > Red]", or for a ticket "anna: SOC-001 StatusChanged [To Do > Done]".</summary>
    private static string Text(JsonElement a)
    {
        string? S(string name) => a.GetProperty(name).ValueKind == JsonValueKind.Null ? null : a.GetProperty(name).ToString();
        var who = a.GetProperty("actor").ValueKind == JsonValueKind.Null ? "Automation" : a.GetProperty("actor").GetProperty("displayName").GetString();
        var ticket = a.GetProperty("ticket").ValueKind == JsonValueKind.Null ? null : a.GetProperty("ticket").GetProperty("key").GetString();
        var what = string.Join(' ', new[] { ticket, S("ticketChange"), S("fieldName"), S("subject"), S("action"), S("detail"), S("name") }.Where(x => !string.IsNullOrEmpty(x)));
        return $"{who}: {what}" + ((S("oldValue") ?? S("newValue")) is null ? "" : $" [{S("oldValue")} > {S("newValue")}]");
    }
    private async Task<List<string>> Texts(string query = "") => [.. (await Lines(query)).Select(Text)];

    /// <summary>What these changes logged, oldest first, and that open boards heard of it.</summary>
    private async Task Logs(Func<Task> change, params string[] expected)
    {
        await Forget();
        await change();
        Assert.Equal(expected, Enumerable.Reverse(await Texts()));
        Assert.Contains(_id, Api.Events.BoardsChanged);
    }

    private async Task<Guid> ColumnId(string name) => await NewContext().Columns.Where(c => c.BoardId == _id && c.Name == name).Select(c => c.Id).SingleAsync();
    private async Task<Guid> AddTicket(string title = "Launch", string column = "To Do") =>
        (await Ok(As(_admin).PostAsJsonAsync($"{Url}/tickets", new { columnId = await ColumnId(column), title }))).GetProperty("id").GetGuid();
    private async Task<Guid> AddLabel(string name, string color = "Blue") =>
        (await Ok(As(_admin).PostAsJsonAsync($"{Url}/labels", new { name, color }))).GetProperty("id").GetGuid();
    private Task Put(string path, object body, User? by = null) => Ok(As(by ?? _admin).PutAsJsonAsync($"{Url}/{path}", body));
    private Task Post(string path, object? body = null, User? by = null) => Ok(As(by ?? _admin).PostAsJsonAsync($"{Url}/{path}", body ?? new { }));
    private Task Delete(string path, User? by = null) => Ok(As(by ?? _admin).DeleteAsync($"{Url}/{path}"));
    private async Task<T> Run<TService, T>(Func<TService, Task<T>> run) where TService : notnull
    {
        using var scope = Api.Services.CreateScope();
        return await run(scope.ServiceProvider.GetRequiredService<TService>());
    }

    // ---- what is written down

    [Fact]
    public async Task A_new_board_starts_with_who_made_it_and_who_was_added()
    {
        await SetUpAsync(clean: false);
        Assert.Equal(["owner: Board Added Social", "owner: Member Added anna [ > Admin]", "anna: Member Added ben [ > Member]"], Enumerable.Reverse(await Texts()));
    }

    [Fact]
    public async Task Board_settings()
    {
        await SetUpAsync();
        await Logs(() => Put("", new { name = "Social media", prefix = "SOC" }), "anna: Board Renamed Social media [Social > Social media]");
        await Logs(() => Put("", new { name = "Social media", prefix = "SM" }, _owner), "owner: Board Changed Prefix Social media [SOC > SM]");
        await Logs(() => Put("", new { name = "Social media", prefix = "SM", subtitle = "Plan" }, _owner), "owner: Board Changed Subtitle Social media [ > Plan]");
        await Logs(() => Put("", new { name = "Social media", prefix = "SM", subtitle = " Plan " }, _owner));
        await Logs(() => Put("", new { name = "Social media", prefix = "SM", subtitle = "" }, _owner), "owner: Board Changed Subtitle Social media [Plan > ]");
        await Logs(() => Put("auto-archive", new { days = 14 }), "anna: Board Changed AutoArchive Social media [ > 14]");
        await Logs(() => Put("auto-archive", new { days = (int?)null }), "anna: Board Changed AutoArchive Social media [14 > ]");
        await Logs(async () =>
        {
            await Post("archive", by: _owner);
            await Post("restore", by: _owner);
        }, "owner: Board Archived Social media", "owner: Board Unarchived Social media");
    }

    [Fact]
    public async Task Columns()
    {
        await SetUpAsync();
        await Logs(() => Post("columns", new { name = "Waiting", category = "Unstarted" }), "anna: Column Added Waiting [ > Unstarted]");
        var id = await ColumnId("Waiting");
        await Logs(() => Put($"columns/{id}", new { name = "On hold", category = "Started" }),
            "anna: Column Renamed On hold [Waiting > On hold]", "anna: Column Changed Category On hold [Unstarted > Started]");
        await Logs(async () => await Post($"columns/{id}/move", new { afterId = await ColumnId("To Do") }), "anna: Column Moved On hold [Done > To Do]");
        await Logs(async () => await Post($"columns/{id}/move", new { afterId = (Guid?)null }), "anna: Column Moved On hold [To Do > Backlog]");
        await Logs(() => Delete($"columns/{id}"), "anna: Column Deleted On hold");
    }

    [Fact]
    public async Task Labels()
    {
        await SetUpAsync();
        await Logs(() => AddLabel("Videos"), "anna: Label Added Videos [ > Blue]");
        var id = NewContext().Labels.Single().Id;
        await Logs(() => Put($"labels/{id}", new { name = "Video", color = "Red" }),
            "anna: Label Renamed Video [Videos > Video]", "anna: Label Changed Color Video [Blue > Red]");
        await Logs(() => Delete($"labels/{id}"), "anna: Label Deleted Video");
    }

    [Fact]
    public async Task Fields_their_options_and_how_they_are_arranged()
    {
        await SetUpAsync();
        await Logs(() => Post("fields", new { name = "Chanel", type = "Dropdown", options = new[] { "Mail", "Web", "Print" } }), "anna: Field Added Chanel [ > Dropdown]");
        var field = NewContext().CustomFields.Include(f => f.Options).Single();
        Guid Option(string name) => field.Options.Single(o => o.Name == name).Id;
        await Logs(() => Put($"fields/{field.Id}", new
        {
            name = "Channel", removedOptions = new[] { Option("Print") },
            options = new object[] { new { id = Option("Mail"), name = "Email" }, new { id = Option("Web"), name = "Web" }, new { name = "Radio" } },
        }),
            "anna: Field Renamed Channel [Chanel > Channel]", "anna: Field Changed Option Channel [Mail > Email]",
            "anna: Field Changed Option Channel [Print > ]", "anna: Field Changed Option Channel [ > Radio]");

        object Shown(string key, bool hidden = false) => new { key, isHidden = hidden };
        var own = CustomField.KeyOf(field.Id);
        await Logs(() => Put("fields", new { fields = new[] { Shown(own), Shown("assignees"), Shown("reporter", true), Shown("labels"), Shown("dueDate"), Shown("priority") } }),
            "anna: Field Moved [Assignees, Reporter, Labels, Due date, Priority, Channel > Channel, Assignees, Reporter, Labels, Due date, Priority]", "anna: Field Hidden Reporter");
        await Logs(() => Put("fields", new { fields = Array.Empty<object>() }), // Reset
            "anna: Field Moved [Channel, Assignees, Reporter, Labels, Due date, Priority > Assignees, Reporter, Labels, Due date, Priority, Channel]", "anna: Field Shown Reporter");
        await Logs(() => Delete($"fields/{field.Id}"), "anna: Field Deleted Channel");
    }

    [Fact]
    public async Task Description_templates()
    {
        await SetUpAsync();
        await Logs(() => Post("description-templates", new { name = "Letter", body = "<p>Goal</p>" }), "anna: Template Added Letter");
        var id = NewContext().DescriptionTemplates.Single().Id;
        await Logs(() => Put($"description-templates/{id}", new { name = "Newsletter", body = "<p>Goal and date</p>" }),
            "anna: Template Renamed Newsletter [Letter > Newsletter]", "anna: Template Changed Text Newsletter");
        await Logs(() => Delete($"description-templates/{id}"), "anna: Template Deleted Newsletter");
    }

    [Fact]
    public async Task Recurring_tickets()
    {
        await SetUpAsync();
        var (label, todo, review) = (await AddLabel("Report"), await ColumnId("To Do"), await ColumnId("Review"));
        object Body(string title, Guid column, string frequency = "Daily", string start = "2026-12-20", object? weekdays = null, Guid[]? people = null, Guid[]? labels = null,
            string? priority = null, string? description = null) => new
            {
                title, columnId = column, frequency, interval = 1, weekdays, startDate = start, assigneeIds = people ?? [], labelIds = labels ?? [], priority, description,
            };
        await Logs(() => Post("recurring", Body("Numbers", todo), _member), "ben: RecurringTicket Added Numbers");
        var id = NewContext().RecurringTasks.Single().Id;
        await Logs(() => Put($"recurring/{id}", Body("Weekly numbers", review, people: [_member.Id, _admin.Id], labels: [label], priority: "High", description: "<p>All</p>")),
            "anna: RecurringTicket Renamed Weekly numbers [Numbers > Weekly numbers]", "anna: RecurringTicket Changed Description Weekly numbers",
            "anna: RecurringTicket Changed Column Weekly numbers [To Do > Review]", "anna: RecurringTicket Changed Priority Weekly numbers [ > High]",
            "anna: RecurringTicket Changed Assignees Weekly numbers [ > anna, ben]", "anna: RecurringTicket Changed Labels Weekly numbers [ > Report]");
        await Logs(() => Put($"recurring/{id}", Body("Weekly numbers", review, "Weekly", "2026-12-21", new[] { "Monday" }, [_member.Id], [label], "High", "<p>All</p>")),
            """anna: RecurringTicket Changed Schedule Weekly numbers [{"frequency":"Daily","interval":1,"weekdays":[],"monthDay":null,"startDate":"2026-12-20","endDate":null} > {"frequency":"Weekly","interval":1,"weekdays":["Monday"],"monthDay":null,"startDate":"2026-12-21","endDate":null}]""",
            "anna: RecurringTicket Changed StartDate Weekly numbers [2026-12-20 > 2026-12-21]",
            "anna: RecurringTicket Changed Assignees Weekly numbers [anna, ben > ben]");
        await Logs(async () =>
        {
            await Post($"recurring/{id}/pause");
            await Post($"recurring/{id}/pause"); // already
            await Post($"recurring/{id}/resume");
        }, "anna: RecurringTicket Paused Weekly numbers", "anna: RecurringTicket Resumed Weekly numbers");
        await Logs(() => Delete($"recurring/{id}"), "anna: RecurringTicket Deleted Weekly numbers");
    }

    [Fact]
    public async Task Editing_a_recurring_ticket_keeps_a_label_that_is_deleted_for_now()
    {
        await SetUpAsync();
        var (gone, stays, todo) = (await AddLabel("Gone"), await AddLabel("Stays"), await ColumnId("To Do"));
        object Body(string title, params Guid[] labels) =>
            new { title, columnId = todo, frequency = "Daily", interval = 1, startDate = "2026-12-20", assigneeIds = Array.Empty<Guid>(), labelIds = labels };
        await Post("recurring", Body("Numbers", gone, stays));
        var id = NewContext().RecurringTasks.Single().Id;
        await Delete($"labels/{gone}");

        await Logs(() => Put($"recurring/{id}", Body("Weekly numbers", stays)), "anna: RecurringTicket Renamed Weekly numbers [Numbers > Weekly numbers]");
        await Logs(() => Put($"recurring/{id}", Body("Weekly numbers")), "anna: RecurringTicket Changed Labels Weekly numbers [Stays > ]");
        await Post($"deletions/{NewContext().Deletions.Single().Id}/restore");
        Assert.Equal(gone, NewContext().RecurringTaskLabels.Single().LabelId);
    }

    [Fact]
    public async Task Members_and_their_roles()
    {
        await SetUpAsync();
        await Logs(() => Put($"members/{_member.Id}", new { role = "Admin" }), "anna: Member Changed Role ben [Member > Admin]");
        await Logs(() => Delete($"members/{_member.Id}"), "anna: Member Deleted ben [Admin > ]");
        await Logs(() => Post("invites", new { email = _outsider.Email, role = "Admin" }), "anna: Member Added outsider [ > Admin]");

        await using (var db = NewContext()) // the same name: only who did it says whether someone left or was removed
            await db.Users.Where(u => u.Id == _outsider.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.DisplayName, "anna"));
        await Logs(() => Delete($"members/{_outsider.Id}"), "anna: Member Deleted anna [Admin > ]");
        await Forget();
        await Delete($"members/{_admin.Id}");
        Assert.Equal(["anna: Member Left anna [Admin > ]"], (await Lines(by: _owner)).Select(Text));
    }

    [Fact]
    public async Task Someone_who_accepts_an_invitation_joins_and_it_says_who_invited_them()
    {
        await SetUpAsync();
        await Post("invites", new { email = "new@example.test", role = "Member" });
        Assert.Empty(await Lines()); // nobody is on the board yet; open invitations are in Board settings

        var token = Regex.Match(NewContext().EmailMessages.Single(m => m.To == "new@example.test").TextBody, "/invite#([A-Za-z0-9_-]+)").Groups[1].Value;
        await Logs(() => Ok(Api.CreateClient().PostAsJsonAsync("/api/invites/accept", new { token, displayName = "Nora", password = "correct horse battery" })),
            "Nora: Member Joined Nora [anna > Member]");
    }

    [Fact]
    public async Task Saving_without_a_change_and_a_refused_change_write_nothing()
    {
        await SetUpAsync();
        var (label, other) = (await AddLabel("Video"), await AddLabel("Print"));
        await Post("description-templates", new { name = "Letter", body = "<p>Goal</p>" });
        await Post("recurring", new { title = "Numbers", columnId = await ColumnId("To Do"), frequency = "Daily", interval = 1, startDate = "2026-12-20", assigneeIds = Array.Empty<Guid>(), labelIds = Array.Empty<Guid>() });
        var (template, recurring, done, todo) = (NewContext().DescriptionTemplates.Single().Id, NewContext().RecurringTasks.Single().Id, await ColumnId("Done"), await ColumnId("To Do"));
        await Forget();

        await Put("", new { name = "Social", prefix = "SOC" });
        await Put("auto-archive", new { days = (int?)null });
        await Put($"labels/{label}", new { name = "Video", color = "Blue" });
        await Put($"columns/{todo}", new { name = "To Do", category = "Unstarted" });
        await Post($"columns/{todo}/move", new { afterId = await ColumnId("Backlog") });
        await Put("fields", new { fields = Array.Empty<object>() });
        await Put($"description-templates/{template}", new { name = "Letter", body = "<p>Goal</p>" });
        await Put($"recurring/{recurring}", new { title = "Numbers", columnId = todo, frequency = "Daily", interval = 1, startDate = "2026-12-20", assigneeIds = Array.Empty<Guid>(), labelIds = Array.Empty<Guid>() });
        await Put($"members/{_member.Id}", new { role = "Member" });
        Assert.Equal(HttpStatusCode.Conflict, (await As(_admin).PutAsJsonAsync($"{Url}/labels/{other}", new { name = "video", color = "Red" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await As(_admin).PutAsJsonAsync($"{Url}/columns/{done}", new { name = "Finished", category = "Started" })).StatusCode);

        Assert.Empty(await Texts());
    }

    [Fact]
    public async Task Of_two_changes_at_once_the_second_starts_from_the_first()
    {
        await SetUpAsync();
        await Ok(WhileWaitingForBoardAsync(_id, () => As(_admin).PutAsJsonAsync($"{Url}", new { name = "Second", prefix = "SOC" }),
            db => db.Boards.Where(b => b.Id == _id).ExecuteUpdateAsync(s => s.SetProperty(b => b.Name, "First"))));
        Assert.Equal(["anna: Board Renamed Second [First > Second]"], await Texts());
    }

    [Fact]
    public async Task A_prefix_taken_at_the_same_moment_is_still_a_409()
    {
        await SetUpAsync();
        var other = NewContext();
        await using var tx = await other.Database.BeginTransactionAsync();
        other.Boards.Add(new Board { Id = Guid.NewGuid(), Name = "Other", Prefix = "SM", CreatedAt = _time.GetUtcNow() });
        await other.SaveChangesAsync();
        var change = As(_owner).PutAsJsonAsync($"{Url}", new { name = "Social", prefix = "SM" });
        for (var i = 0; i < 200 && await NewContext().Database.SqlQuery<int>($"SELECT count(*)::int AS \"Value\" FROM pg_locks WHERE NOT granted").SingleAsync() == 0; i++)
            await Task.Delay(25);
        await tx.CommitAsync();

        var r = await change;
        Assert.Equal((HttpStatusCode.Conflict, "PREFIX_TAKEN"), (r.StatusCode, (await Json(r)).GetProperty("code").GetString()));
        Assert.Empty(await Texts());
    }

    // ---- together with the tickets

    [Fact]
    public async Task Tickets_and_the_board_come_together_newest_first()
    {
        await SetUpAsync();
        var ticket = await AddTicket();
        await Post("columns", new { name = "Waiting", category = "Unstarted" });
        await Post($"tickets/{ticket}/move", new { columnId = await ColumnId("Review") }, _member);
        await Post($"tickets/{ticket}/comments", new { body = "<p>Done?</p>" }, _member);

        Assert.Equal(["ben: SOC-001 CommentAdded", "ben: SOC-001 StatusChanged [To Do > Review]", "anna: Column Added Waiting [ > Unstarted]", "anna: SOC-001 Created [ > Launch]"],
            await Texts());
        var line = (await Lines())[^1].GetProperty("ticket");
        Assert.Equal(("SOC-001", "Launch", false), (line.GetProperty("key").GetString(), line.GetProperty("title").GetString(), line.GetProperty("isDeleted").GetBoolean()));
    }

    [Fact]
    public async Task A_change_to_the_board_that_touches_many_tickets_is_one_line()
    {
        await SetUpAsync();
        var label = await AddLabel("Video");
        var tickets = new[] { await AddTicket("One"), await AddTicket("Two"), await AddTicket("Three") };
        foreach (var t in tickets)
        {
            await Post($"tickets/{t}/labels", new { labelId = label });
            await Post($"tickets/{t}/assignees", new { userId = _member.Id });
        }

        await Logs(() => Delete($"labels/{label}"), "anna: Label Deleted Video");
        Assert.Equal(["anna: SOC-002 LabelRemoved [Video > ]"], await Texts("?ticket=2")); // the ticket's own story is complete
        var deletion = (await Ok(As(_admin).GetAsync($"{Url}/deletions")))[0].GetProperty("id").GetGuid();
        await Logs(() => Post($"deletions/{deletion}/restore"), "anna: Label Restored Video");
        await Logs(() => Delete($"members/{_member.Id}"), "anna: Member Deleted ben [Member > ]");
        Assert.Equal(["anna: SOC-003 AssigneeRemoved [ben > ]"], await Texts("?ticket=3"));
    }

    [Fact]
    public async Task Every_line_of_a_ticket_belongs_to_its_board()
    {
        await SetUpAsync();
        var label = await AddLabel("Video");
        var ticket = await AddTicket();
        await Post($"tickets/{ticket}/labels", new { labelId = label });
        await Post($"tickets/{ticket}/assignees", new { userId = _owner.Id });
        await Post($"tickets/{ticket}/comments", new { body = "<p>Hi</p>" });
        await Delete($"comments/{NewContext().Comments.Single().Id}");
        await Post($"deletions/{NewContext().Deletions.Single().Id}/restore");
        await Post($"tickets/{ticket}/move", new { columnId = await ColumnId("Done") });
        await Put("auto-archive", new { days = 1 });
        await Post("recurring", new { title = "Numbers", columnId = await ColumnId("To Do"), frequency = "Daily", interval = 1, startDate = "2026-12-14", assigneeIds = Array.Empty<Guid>(), labelIds = Array.Empty<Guid>() });
        _time.Advance(TimeSpan.FromDays(3));
        Assert.Equal(1, await Run((AutoArchiveService s) => s.RunAsync(CancellationToken.None)));
        Assert.True(await Run((RecurringTicketGenerator s) => s.ProcessDueAsync(CancellationToken.None)) > 0);
        await Ok(As(_owner).DeleteAsync($"{Url}/labels/{label}"));
        await Ok(As(await TestUsers.AddAsync(NewContext(), "second@example.test", WorkspaceRole.Admin)).PutAsJsonAsync($"/api/users/{_owner.Id}/role", new { role = "Member" }));

        var lines = await NewContext().TicketActivity.Select(a => new { a.BoardId, Ticket = a.Ticket.BoardId, a.Type }).ToListAsync();
        Assert.All(lines, l => Assert.Equal(_id, l.BoardId));
        Assert.Superset(new HashSet<TicketActivityType>
        {
            TicketActivityType.Archived, TicketActivityType.CreatedByRecurrence, TicketActivityType.CommentRestored, TicketActivityType.LabelRemoved,
        }, lines.Select(l => l.Type).ToHashSet());
        Assert.Contains("Automation: SOC-001 Archived", await Texts());
    }

    // ---- deletions

    [Fact]
    public async Task A_line_that_says_something_was_deleted_offers_to_restore_it_while_that_is_possible()
    {
        await SetUpAsync();
        var ticket = await AddTicket();
        await Post($"tickets/{ticket}/comments", new { body = "<p>Hi</p>" });
        await Delete($"comments/{NewContext().Comments.Single().Id}");
        _time.Advance(TimeSpan.FromMinutes(1));
        await Delete($"tickets/{ticket}");
        async Task<List<(string, bool? First)>> Restorable() => [.. (await Lines()).Where(l => l.GetProperty("deletion").ValueKind != JsonValueKind.Null)
            .Select(l => (Text(l), (bool?)l.GetProperty("deletion").GetProperty("ticketDeleted").GetBoolean()))];
        Assert.Equal([("anna: SOC-001 Deleted", false), ("anna: SOC-001 CommentDeleted [anna > ]", true)], await Restorable());
        Assert.All(await Lines(), l => Assert.True(l.GetProperty("ticket").GetProperty("isDeleted").GetBoolean()));

        var id = (await Lines())[0].GetProperty("deletion").GetProperty("id").GetGuid();
        await Post($"deletions/{id}/restore");
        await Post($"tickets/{ticket}/comments", new { body = "<p>Again</p>" });
        Assert.Equal([("anna: SOC-001 CommentDeleted [anna > ]", false)], await Restorable());
        Assert.Contains("anna: SOC-001 RestoredFromDeleted [ > To Do]", await Texts());
        _time.Advance(TimeSpan.FromMinutes(1));
        await Delete($"tickets/{ticket}"); // only the last time it was deleted
        Assert.Equal(1, (await Restorable()).Count(l => l.Item1 == "anna: SOC-001 Deleted"));
    }

    [Fact]
    public async Task Every_kind_of_deletion_points_to_its_own_line()
    {
        await SetUpAsync();
        var (ticket, label) = (await AddTicket(), await AddLabel("Video"));
        await Post("fields", new { name = "Budget", type = "Number" });
        await Post("description-templates", new { name = "Letter", body = "<p>Goal</p>" });
        await Post("recurring", new { title = "Numbers", columnId = await ColumnId("To Do"), frequency = "Daily", interval = 1, startDate = "2026-12-20", assigneeIds = Array.Empty<Guid>(), labelIds = Array.Empty<Guid>() });
        await Post($"tickets/{ticket}/comments", new { body = "<p>Hi</p>" });
        var form = new MultipartFormDataContent { { new ByteArrayContent([1, 2, 3]), "file", "brief.txt" } };
        await Ok(As(_admin).PostAsync($"{Url}/tickets/{ticket}/attachments", form));
        var db = NewContext();
        foreach (var path in new[] { $"labels/{label}", $"fields/{db.CustomFields.Single().Id}", $"description-templates/{db.DescriptionTemplates.Single().Id}",
                     $"recurring/{db.RecurringTasks.Single().Id}", $"comments/{db.Comments.Single().Id}", $"attachments/{db.Attachments.Single().Id}", $"tickets/{ticket}" })
            await Delete(path);

        var deletions = (await Lines()).Select(l => l.GetProperty("deletion")).Where(d => d.ValueKind != JsonValueKind.Null).ToList();
        Assert.Equal(Enum.GetNames<DeletedKind>().Order(), deletions.Select(d => d.GetProperty("kind").GetString()!).Order());
    }

    [Fact]
    public async Task What_is_deleted_for_good_leaves_a_line_without_what_it_was_called()
    {
        await SetUpAsync();
        var (secret, old) = (await AddTicket("Salary of Ben"), await AddTicket("Old"));
        await Delete($"tickets/{secret}", _member);
        var label = await AddLabel("Video");
        await Delete($"labels/{label}");
        async Task<Guid> Deletion(string kind) => await NewContext().Deletions.Where(d => d.Kind == Enum.Parse<DeletedKind>(kind)).Select(d => d.Id).SingleAsync();
        await Logs(async () =>
        {
            await Delete($"deletions/{await Deletion("Ticket")}");
            await Delete($"deletions/{await Deletion("Label")}");
        }, "anna: SOC-001 Ticket DeletedForGood [ben > ]", "anna: Label DeletedForGood Video");
        Assert.DoesNotContain("Salary", (await Ok(As(_admin).GetAsync($"{Url}/activity"))).ToString());
        Assert.Equal(["anna: SOC-001 Ticket DeletedForGood [ben > ]"], await Texts("?ticket=1"));

        await Delete($"tickets/{old}");
        await Forget();
        _time.Advance(TimeSpan.FromDays(31));
        await Run((DeletionService s) => s.CleanupAsync(CancellationToken.None));
        Assert.Equal(["Automation: SOC-002 Ticket DeletedForGood [anna > ]"], await Texts());
    }

    [Fact]
    public async Task A_comment_deleted_for_good_still_leads_to_its_ticket()
    {
        await SetUpAsync();
        var ticket = await AddTicket();
        await Post($"tickets/{ticket}/comments", new { body = "<p>Private</p>" });
        await Delete($"comments/{NewContext().Comments.Single().Id}");
        await Logs(async () => await Delete($"deletions/{NewContext().Deletions.Single().Id}"), "anna: SOC-001 Comment DeletedForGood");
        async Task Leads(string? title, bool isDeleted)
        {
            var line = (await Lines()).Single(l => l.GetProperty("action").ToString() == "DeletedForGood" && l.GetProperty("subject").ToString() == "Comment").GetProperty("ticket");
            Assert.Equal((title, isDeleted), (line.GetProperty("title").GetString(), line.GetProperty("isDeleted").GetBoolean()));
        }
        await Leads("Launch", false);
        await Delete($"tickets/{ticket}");
        await Leads("Launch", true);
        await Delete($"deletions/{NewContext().Deletions.Single().Id}");
        await Leads(null, true);
    }

    [Fact]
    public async Task One_the_cleanup_cant_remove_isnt_said_to_be_gone()
    {
        await SetUpAsync();
        await Delete($"labels/{await AddLabel("Stuck")}");
        _time.Advance(TimeSpan.FromMinutes(1));
        await Delete($"labels/{await AddLabel("Loose")}");
        await Forget();
        await Db.Database.ExecuteSqlRawAsync("""
            CREATE FUNCTION refuse() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN RAISE EXCEPTION 'stuck'; END $$;
            CREATE TRIGGER refuse BEFORE DELETE ON "Labels" FOR EACH ROW WHEN (OLD."Name" = 'Stuck') EXECUTE FUNCTION refuse();
            """);
        _time.Advance(TimeSpan.FromDays(31));

        Assert.Equal(1, await Run((DeletionService s) => s.CleanupAsync(CancellationToken.None)));
        Assert.Equal(["Automation: Label DeletedForGood Loose [anna > ]"], await Texts());
    }

    [Fact]
    public async Task A_label_restored_under_another_name_says_both()
    {
        await SetUpAsync();
        await Delete($"labels/{await AddLabel("Video")}");
        await AddLabel("Video");
        await Logs(async () => await Post($"deletions/{NewContext().Deletions.Single().Id}/restore", new { name = "Film" }), "anna: Label Restored Film [Video > ]");
    }

    // ---- looking for something

    [Fact]
    public async Task Filters_can_be_combined()
    {
        await SetUpAsync();
        var (first, second) = (await AddTicket("One"), await AddTicket("Two"));
        await Post($"tickets/{first}/comments", new { body = "<p>Hi</p>" }, _member);
        await Post($"tickets/{second}/comments", new { body = "<p>Hi</p>" });
        await AddLabel("Video");
        await Post("columns", new { name = "Waiting", category = "Unstarted" });
        await Delete($"tickets/{second}", _member);
        var auto = NewContext();
        auto.TicketActivity.Add(new TicketActivity { Id = Guid.NewGuid(), TicketId = first, BoardId = _id, Type = TicketActivityType.Archived, CreatedAt = _time.GetUtcNow() });
        await auto.SaveChangesAsync();

        async Task Shows(string query, params string[] expected) => Assert.Equal(expected.Order(), (await Texts(query)).Order());
        await Shows($"?personId={_member.Id}", "ben: SOC-001 CommentAdded", "ben: SOC-002 Deleted");
        await Shows("?automation=true", "Automation: SOC-001 Archived");
        await Shows("?ticket=2", "anna: SOC-002 Created [ > Two]", "anna: SOC-002 CommentAdded", "ben: SOC-002 Deleted"); // also a deleted one
        await Shows("?kind=Comments", "ben: SOC-001 CommentAdded", "anna: SOC-002 CommentAdded");
        await Shows("?kind=Labels", "anna: Label Added Video [ > Blue]");
        await Shows("?kind=Columns", "anna: Column Added Waiting [ > Unstarted]");
        await Shows("?kind=Tickets", "anna: SOC-001 Created [ > One]", "anna: SOC-002 Created [ > Two]", "ben: SOC-002 Deleted", "Automation: SOC-001 Archived");
        await Shows($"?kind=Comments&personId={_admin.Id}&ticket=2", "anna: SOC-002 CommentAdded");
        await Shows("?ticket=99");
        await Shows("?kind=Members");

        async Task Deleted(string query, int count) => Assert.Equal(count, (await Ok(As(_admin).GetAsync($"{Url}/deletions{query}"))).GetArrayLength());
        await Deleted("", 1);
        await Deleted($"?personId={_member.Id}&ticket=2&kind=Tickets", 1);
        await Deleted($"?personId={_admin.Id}", 0);
        await Deleted("?ticket=1", 0);
        await Deleted("?kind=Labels", 0);
        await Deleted("?automation=true", 0);
        Assert.Equal(HttpStatusCode.BadRequest, (await As(_admin).GetAsync($"{Url}/activity?kind=Everything")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await As(_admin).GetAsync($"{Url}/activity?before=2026-12-14T09:00:00Z")).StatusCode);
    }

    [Fact]
    public void Every_subject_has_a_kind() =>
        Assert.Equal(Enum.GetValues<ActivityKind>(), Enum.GetValues<BoardSubject>().Select(ActivityService.KindOf).Distinct().Order());

    [Fact]
    public async Task Pages_follow_each_other_without_a_gap_or_a_double()
    {
        await SetUpAsync();
        var ticket = await AddTicket();
        await Forget();
        var db = NewContext();
        for (var i = 0; i < 70; i++) // many share their time, over both tables, so pages end in the middle of a moment
        {
            var at = _time.GetUtcNow().AddSeconds(i / 9);
            db.TicketActivity.Add(new TicketActivity { Id = Guid.NewGuid(), Step = i % 3, TicketId = ticket, BoardId = _id, ActorId = _admin.Id, Type = TicketActivityType.TitleChanged, CreatedAt = at });
            db.BoardActivity.Add(new BoardActivity { Id = Guid.NewGuid(), Step = i % 3, BoardId = _id, ActorId = _admin.Id, Subject = BoardSubject.Label, Action = BoardAction.Added, Name = $"L{i}", CreatedAt = at });
        }
        await db.SaveChangesAsync();

        var all = await Lines();
        for (var page = all; page.Count == ActivityService.PageSize;)
        {
            var last = page[^1];
            page = await Lines($"?before={Uri.EscapeDataString(last.GetProperty("createdAt").GetString()!)}&beforeStep={last.GetProperty("step").GetInt32()}&beforeId={last.GetProperty("id").GetString()}");
            all = [.. all, .. page];
        }

        Assert.Equal((140, 140), (all.Count, all.Select(l => l.GetProperty("id").GetGuid()).Distinct().Count()));
        var order = all.Select(l => (l.GetProperty("createdAt").GetDateTimeOffset(), l.GetProperty("step").GetInt32())).ToList();
        Assert.Equal(order.OrderByDescending(o => o), order);
    }

    // ---- who sees it

    [Fact]
    public async Task Only_admins_of_this_board_see_it_and_only_this_board()
    {
        await SetUpAsync();
        await AddTicket();
        var other = (await Ok(As(_owner).PostAsJsonAsync("/api/boards", new { name = "Secret", prefix = "SEC" }))).GetProperty("id").GetGuid();
        await Ok(As(_owner).PostAsJsonAsync($"/api/boards/{other}/labels", new { name = "Hidden", color = "Blue" }));

        foreach (var path in new[] { "activity", "activity/people" })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await As(_member).GetAsync($"{Url}/{path}")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await As(_outsider).GetAsync($"{Url}/{path}")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await As(_admin).GetAsync($"/api/boards/{other}/{path}")).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await As(_owner).GetAsync($"{Url}/{path}")).StatusCode);
        }
        Assert.Equal(["anna: SOC-001 Created [ > Launch]"], await Texts());
        await Post("archive", by: _owner);
        Assert.Equal(HttpStatusCode.Forbidden, (await As(_admin).GetAsync($"{Url}/activity")).StatusCode); // read-only: restore the board first
    }

    [Fact]
    public async Task The_people_filter_has_everyone_who_did_something_also_who_left()
    {
        await SetUpAsync();
        var ticket = await AddTicket();
        await Post($"tickets/{ticket}/comments", new { body = "<p>Hi</p>" }, _member);
        await Delete($"members/{_member.Id}", _owner);
        var people = (await Ok(As(_admin).GetAsync($"{Url}/activity/people"))).EnumerateArray().Select(p => p.GetProperty("displayName").GetString());
        Assert.Equal(["anna", "ben", "owner"], people);
    }

    [Fact]
    public async Task A_deleted_board_takes_its_activity_along()
    {
        await SetUpAsync();
        await AddTicket();
        await AddLabel("Video");
        await Post("archive", by: _owner);
        await Ok(As(_owner).DeleteAsync(Url));
        Assert.Empty(NewContext().BoardActivity);
        Assert.Empty(NewContext().TicketActivity);
    }
}
