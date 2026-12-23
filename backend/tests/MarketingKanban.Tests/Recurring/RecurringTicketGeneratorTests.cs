using System.Net.Http.Json;
using System.Text.Json;
using MarketingKanban.Application.Abstractions;
using MarketingKanban.Application.Recurring;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;
using MarketingKanban.Tests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace MarketingKanban.Tests.Recurring;

/// <summary>business-rules#Recurring tickets: the generator (#31).</summary>
[Collection(DatabaseCollection.Name)]
public class RecurringTicketGeneratorTests(PostgresFixture fixture) : DatabaseTestBase(fixture)
{
    // Friday 11 Dec 2026, 10:00 in Brussels (UTC+1 in winter: 06:00 there is 05:00 UTC).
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
                services.AddSingleton<MarketingKanban.Application.Realtime.IBoardEvents>(Events);
            });
        }

        public RecordingBoardEvents Events { get; } = new();
    }

    /// <summary>Which boards were told to reload.</summary>
    public sealed class RecordingBoardEvents : MarketingKanban.Application.Realtime.IBoardEvents
    {
        public System.Collections.Concurrent.ConcurrentQueue<Guid> BoardsChanged { get; } = new();
        public Task TicketChangedAsync(MarketingKanban.Application.Tickets.TicketDto card, CancellationToken ct = default) => Task.CompletedTask;
        public Task TicketDeletedAsync(Guid boardId, Guid ticketId, Guid deletedBy, CancellationToken ct = default) => Task.CompletedTask;
        public Task BoardChangedAsync(Guid boardId, CancellationToken ct = default)
        {
            BoardsChanged.Enqueue(boardId);
            return Task.CompletedTask;
        }
        public Task AccessChangedAsync(Guid userId, CancellationToken ct = default) => Task.CompletedTask;
        public Task SessionsEndedAsync(Guid userId, CancellationToken ct = default) => Task.CompletedTask;
    }

    private Factory? _api;
    private Factory Api => _api ??= CreateApi(cs => new Factory(cs, _time));
    private HttpClient As(User user) => Api.CreateClient().As(user.Id);

    private static async Task<JsonElement> Json(HttpResponseMessage r) =>
        JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement;

    private User _member = null!, _colleague = null!, _leaver = null!;
    private Board _board = null!;
    private Guid _todo, _done, _label;

    private async Task SetUpAsync()
    {
        _member = await TestUsers.AddAsync(NewContext(), "member@example.test");
        _colleague = await TestUsers.AddAsync(NewContext(), "colleague@example.test");
        _leaver = await TestUsers.AddAsync(NewContext(), "leaver@example.test");
        _board = new Board { Id = Guid.NewGuid(), Name = "Social", Prefix = "SOC", CreatedAt = _time.GetUtcNow() };
        foreach (var (name, category, position) in Column.Defaults)
            _board.Columns.Add(new Column { Id = Guid.NewGuid(), Name = name, Category = category, Position = position });
        _board.Members.Add(new BoardMember { UserId = _member.Id, Role = BoardRole.Admin, AddedAt = _time.GetUtcNow() });
        foreach (var user in new[] { _colleague, _leaver })
            _board.Members.Add(new BoardMember { UserId = user.Id, Role = BoardRole.Member, AddedAt = _time.GetUtcNow() });
        var label = new Label { Id = Guid.NewGuid(), BoardId = _board.Id, Name = "Report", Color = LabelColor.Blue };
        var db = NewContext();
        db.Boards.Add(_board);
        db.Labels.Add(label);
        await db.SaveChangesAsync();
        _label = label.Id;
        _todo = _board.Columns.Single(c => c.Name == "To Do").Id;
        _done = _board.Columns.Single(c => c.Category == ColumnCategory.Done).Id;
    }

    private async Task<Guid> TemplateAsync(object? over = null)
    {
        var body = new Dictionary<string, object?>
        {
            ["title"] = "Daily standup notes", ["description"] = "<p>Write them up</p>", ["columnId"] = _todo, ["priority"] = "Medium",
            ["assigneeIds"] = new[] { _colleague.Id, _leaver.Id }, ["labelIds"] = new[] { _label },
            ["frequency"] = "Daily", ["interval"] = 1, ["startDate"] = "2026-12-12",
        };
        if (over is not null)
            foreach (var p in over.GetType().GetProperties())
                body[p.Name] = p.GetValue(over);
        var r = await As(_member).PostAsJsonAsync($"/api/boards/{_board.Id}/recurring", body);
        r.EnsureSuccessStatusCode();
        return (await Json(r)).GetProperty("id").GetGuid();
    }

    private async Task<int> Run()
    {
        using var scope = Api.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<RecurringTicketGenerator>().ProcessDueAsync(CancellationToken.None);
    }

    /// <summary>Moves the clock to <paramref name="hh"/>:<paramref name="mm"/> Brussels time (winter) on that December day.</summary>
    private void At(int day, int hh, int mm = 0) =>
        _time.SetUtcNow(new DateTimeOffset(2026, 12, day, hh, mm, 0, TimeSpan.FromHours(1)).ToUniversalTime());

    private List<Ticket> Tickets() => NewContext().Tickets.AsNoTracking().OrderBy(t => t.Number).ToList();
    private DateOnly? NextRun(Guid id) => NewContext().RecurringTasks.Single(r => r.Id == id).NextRunDate;

    [Fact]
    public async Task The_ticket_appears_at_six_with_the_templates_content()
    {
        await SetUpAsync();
        var id = await TemplateAsync();

        At(12, 5, 59);
        Assert.Equal(0, await Run());
        At(12, 6);
        Assert.Equal(1, await Run());

        var ticket = Assert.Single(Tickets());
        Assert.Equal(("Daily standup notes", "<p>Write them up</p>", new DateOnly(2026, 12, 12), TicketPriority.Medium, _todo, 1),
            (ticket.Title, ticket.Description, ticket.DueDate, ticket.Priority, ticket.ColumnId, ticket.Number));
        Assert.Equal(_member.Id, ticket.CreatedById);
        Assert.Equal(_member.Id, ticket.ReporterId);
        var db = NewContext();
        Assert.Equal(new[] { _colleague.Id, _leaver.Id }.Order(), db.TicketAssignees.Where(a => a.TicketId == ticket.Id).Select(a => a.UserId).ToList().Order());
        Assert.Equal(_label, db.TicketLabels.Single(l => l.TicketId == ticket.Id).LabelId);
        Assert.Equal(new[] { _member.Id, _colleague.Id, _leaver.Id }.Order(),
            db.TicketWatchers.Where(w => w.TicketId == ticket.Id).Select(w => w.UserId).ToList().Order());
        Assert.Equal(new DateOnly(2026, 12, 13), NextRun(id));

        var activity = Assert.Single((await Json(await As(_member).GetAsync($"/api/boards/{_board.Id}/tickets/{ticket.Id}/activity"))).EnumerateArray());
        Assert.Equal("CreatedByRecurrence", activity.GetProperty("type").GetString());
        Assert.Equal(JsonValueKind.Null, activity.GetProperty("actor").ValueKind);
        Assert.Equal("Daily standup notes", activity.GetProperty("newValue").GetString());
    }

    [Fact]
    public async Task Running_twice_or_at_the_same_time_never_makes_a_date_twice()
    {
        await SetUpAsync();
        await TemplateAsync();
        At(12, 6, 1);

        var results = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Run()));
        Assert.Equal(0, await Run());

        Assert.Equal(1, results.Sum());
        Assert.Single(Tickets());
        Assert.Equal(1, NewContext().Boards.Single(b => b.Id == _board.Id).TicketCounter); // no number used up by a loser
    }

    [Fact]
    public async Task Missed_days_are_caught_up_each_due_on_its_own_date()
    {
        await SetUpAsync();
        var id = await TemplateAsync();

        At(16, 9); // the server was down from the 12th
        Assert.Equal(5, await Run());

        Assert.Equal(Enumerable.Range(12, 5).Select(d => (DateOnly?)new DateOnly(2026, 12, d)), Tickets().Select(t => t.DueDate));
        Assert.Equal(Enumerable.Range(1, 5), Tickets().Select(t => t.Number));
        Assert.Equal(new DateOnly(2026, 12, 17), NextRun(id));
    }

    [Fact]
    public async Task Live_boards_are_told_once_per_board_after_the_pass()
    {
        await SetUpAsync();
        await TemplateAsync();
        await TemplateAsync(new { title = "Second" });
        At(12, 7);
        while (Api.Events.BoardsChanged.TryDequeue(out _)) { } // creating the templates may have sent some

        Assert.Equal(2, await Run());
        Assert.Equal([_board.Id], Api.Events.BoardsChanged.ToArray());

        Assert.Equal(0, await Run()); // nothing new: nothing sent
        Assert.Single(Api.Events.BoardsChanged);
    }

    [Fact]
    public async Task The_end_date_and_weekdays_are_respected()
    {
        await SetUpAsync();
        var daily = await TemplateAsync(new { endDate = "2026-12-13" });
        await TemplateAsync(new { title = "Weekly", frequency = "Weekly", weekdays = new[] { "Monday", "Wednesday" } });

        At(20, 7);
        await Run();

        Assert.Equal(2, Tickets().Count(t => t.Title == "Daily standup notes"));
        Assert.Null(NextRun(daily));
        Assert.Equal(new DateOnly?[] { new(2026, 12, 14), new(2026, 12, 16) }, Tickets().Where(t => t.Title == "Weekly").Select(t => t.DueDate));
    }

    [Fact]
    public async Task Paused_templates_and_archived_boards_create_nothing_and_catch_nothing_up()
    {
        await SetUpAsync();
        var id = await TemplateAsync();
        await As(_member).PostAsync($"/api/boards/{_board.Id}/recurring/{id}/pause", null);

        At(13, 7);
        Assert.Equal(0, await Run());
        Assert.Equal(new DateOnly(2026, 12, 12), NextRun(id)); // untouched while paused

        await As(_member).PostAsync($"/api/boards/{_board.Id}/recurring/{id}/resume", null);
        var db = NewContext();
        db.Boards.Single(b => b.Id == _board.Id).IsArchived = true;
        await db.SaveChangesAsync();
        Assert.Equal(0, await Run());
        Assert.Equal(new DateOnly(2026, 12, 14), NextRun(id)); // the 13th passed without a ticket

        var restored = NewContext();
        restored.Boards.Single(b => b.Id == _board.Id).IsArchived = false;
        await restored.SaveChangesAsync();
        At(14, 6);
        Assert.Equal(1, await Run());
        Assert.Equal(new DateOnly(2026, 12, 14), Assert.Single(Tickets()).DueDate);
    }

    [Fact]
    public async Task People_who_cant_see_the_board_any_more_are_left_out()
    {
        await SetUpAsync();
        await TemplateAsync(new { assigneeIds = new[] { _colleague.Id, _leaver.Id } });
        var db = NewContext();
        db.BoardMembers.Remove(db.BoardMembers.Single(m => m.UserId == _leaver.Id && m.BoardId == _board.Id)); // left without the cleanup
        db.Users.Single(u => u.Id == _colleague.Id).IsDisabled = true;
        await db.SaveChangesAsync();

        At(12, 6);
        await Run();

        var ticket = Assert.Single(Tickets());
        Assert.Empty(NewContext().TicketAssignees.Where(a => a.TicketId == ticket.Id));
        Assert.Equal(_member.Id, NewContext().TicketWatchers.Single(w => w.TicketId == ticket.Id).UserId);
    }

    [Fact]
    public async Task A_rule_change_that_lands_on_a_done_date_doesnt_make_it_again_and_a_done_column_completes()
    {
        await SetUpAsync();
        var id = await TemplateAsync(new { columnId = _done });
        At(12, 6);
        await Run();
        Assert.NotNull(Assert.Single(Tickets()).CompletedAt);

        // Changing the rule starts again from today (the 12th), whose ticket exists.
        await As(_member).PutAsJsonAsync($"/api/boards/{_board.Id}/recurring/{id}", new
        {
            title = "Daily standup notes", columnId = _done, frequency = "Daily", interval = 2, startDate = "2026-12-12",
            assigneeIds = Array.Empty<Guid>(), labelIds = Array.Empty<Guid>(),
        });
        Assert.Equal(new DateOnly(2026, 12, 12), NextRun(id));
        Assert.Equal(0, await Run());

        Assert.Single(Tickets());
        Assert.Equal(new DateOnly(2026, 12, 14), NextRun(id));
    }

    [Fact]
    public async Task Only_a_duplicate_date_counts_as_done_other_database_errors_are_not()
    {
        await SetUpAsync();
        var id = await TemplateAsync();
        var db = NewContext();
        db.RecurringOccurrences.Add(new RecurringOccurrence { RecurringTaskId = id, OccurrenceDate = new DateOnly(2026, 12, 12), CreatedAt = _time.GetUtcNow() });
        await db.SaveChangesAsync();

        var duplicate = NewContext();
        duplicate.RecurringOccurrences.Add(new RecurringOccurrence { RecurringTaskId = id, OccurrenceDate = new DateOnly(2026, 12, 12), CreatedAt = _time.GetUtcNow() });
        var unique = await Assert.ThrowsAsync<DbUpdateException>(() => duplicate.SaveChangesAsync());
        Assert.True(duplicate.IsUniqueViolation(unique));

        var orphan = NewContext();
        orphan.RecurringOccurrences.Add(new RecurringOccurrence { RecurringTaskId = Guid.NewGuid(), OccurrenceDate = new DateOnly(2026, 12, 12), CreatedAt = _time.GetUtcNow() });
        var foreignKey = await Assert.ThrowsAsync<DbUpdateException>(() => orphan.SaveChangesAsync());
        Assert.False(orphan.IsUniqueViolation(foreignKey));
    }

    [Fact]
    public async Task A_template_that_keeps_failing_backs_off_and_doesnt_hold_up_the_others()
    {
        await SetUpAsync();
        var broken = await TemplateAsync(new { title = "Broken", startDate = "2026-12-11" });
        var healthy = await TemplateAsync(new { title = "Healthy" });
        // Break it the way no API allows: its column disappears (foreign keys off for this one statement).
        var db = NewContext();
        await db.Database.ExecuteSqlRawAsync(
            "SET session_replication_role = replica; UPDATE \"RecurringTasks\" SET \"ColumnId\" = {0} WHERE \"Id\" = {1}; SET session_replication_role = DEFAULT;",
            Guid.NewGuid(), broken);

        At(12, 6);
        Assert.Equal(1, await Run());
        var failedAt = NewContext().RecurringTasks.Single(r => r.Id == broken).LastFailedAt;
        Assert.NotNull(failedAt);
        Assert.Equal(new DateOnly(2026, 12, 11), NextRun(broken)); // its date isn't lost

        At(12, 6, 30);
        await Run();
        Assert.Equal(failedAt, NewContext().RecurringTasks.Single(r => r.Id == broken).LastFailedAt); // not tried again within the hour
        Assert.Equal("Healthy", Assert.Single(Tickets()).Title);
        Assert.Null(NewContext().RecurringTasks.Single(r => r.Id == healthy).LastFailedAt);
    }

    [Fact]
    public async Task One_deleted_while_its_ticket_is_being_created_creates_nothing()
    {
        await SetUpAsync();
        var id = await TemplateAsync();
        At(12, 6);

        var created = await WhileWaitingForBoardAsync(_board.Id, Run,
            db => db.RecurringTasks.Where(r => r.Id == id).MarkDeletedAsync(_time.GetUtcNow(), CancellationToken.None));

        Assert.Equal(0, created);
        Assert.Empty(Tickets());
        Assert.Empty(NewContext().RecurringOccurrences);
        Assert.Equal(0, NewContext().Boards.Single(b => b.Id == _board.Id).TicketCounter);
    }

    [Fact]
    public async Task A_ticket_gets_what_the_template_says_at_that_moment_and_no_label_deleted_meanwhile()
    {
        await SetUpAsync();
        var id = await TemplateAsync();
        At(12, 6);

        var created = await WhileWaitingForBoardAsync(_board.Id, Run, async db =>
        {
            await db.Labels.Where(l => l.Id == _label).MarkDeletedAsync(_time.GetUtcNow(), CancellationToken.None);
            await db.RecurringTasks.Where(r => r.Id == id).ExecuteUpdateAsync(s => s.SetProperty(r => r.Title, "Standup"));
        });

        Assert.Equal(1, created);
        Assert.Equal("Standup", Assert.Single(Tickets()).Title);
        Assert.Empty(NewContext().TicketLabels.WithDeleted()); // so restoring the label doesn't put it on this ticket
    }

    [Fact]
    public async Task One_moved_to_another_date_meanwhile_doesnt_create_the_old_one()
    {
        await SetUpAsync();
        var id = await TemplateAsync();
        At(12, 6);

        var created = await WhileWaitingForBoardAsync(_board.Id, Run,
            db => db.RecurringTasks.Where(r => r.Id == id).ExecuteUpdateAsync(s => s.SetProperty(r => r.NextRunDate, new DateOnly(2026, 12, 20))));

        Assert.Equal(0, created);
        Assert.Empty(Tickets());
        Assert.Equal(new DateOnly(2026, 12, 20), NextRun(id));
    }

    [Fact]
    public async Task Deleting_a_created_ticket_doesnt_bring_it_back()
    {
        await SetUpAsync();
        var id = await TemplateAsync();
        At(12, 6);
        await Run();
        var ticket = Assert.Single(Tickets());
        await As(_member).DeleteAsync($"/api/boards/{_board.Id}/tickets/{ticket.Id}");

        var db = NewContext();
        db.RecurringTasks.Single(r => r.Id == id).NextRunDate = new DateOnly(2026, 12, 12);
        await db.SaveChangesAsync();
        await Run();

        Assert.Empty(Tickets());

        await DeleteForGoodAsync(As(_member), ticket.Id);
        db = NewContext();
        db.RecurringTasks.Single(r => r.Id == id).NextRunDate = new DateOnly(2026, 12, 12);
        await db.SaveChangesAsync();
        await Run();

        Assert.Empty(Tickets());
        Assert.Null(NewContext().RecurringOccurrences.Single().TicketId);
    }
}
