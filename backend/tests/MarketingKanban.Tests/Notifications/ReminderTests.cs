using System.Net.Http.Json;
using System.Text.Json;
using MarketingKanban.Application.Notifications;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;
using MarketingKanban.Tests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace MarketingKanban.Tests.Notifications;

/// <summary>business-rules#Reminders (#32).</summary>
[Collection(DatabaseCollection.Name)]
public class ReminderTests(PostgresFixture fixture) : DatabaseTestBase(fixture)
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

    private User _lead = null!, _ann = null!, _bob = null!;
    private Board _board = null!;
    private Guid _todo, _done;

    private async Task SetUpAsync()
    {
        _lead = await TestUsers.AddAsync(NewContext(), "lead@example.test");
        _ann = await TestUsers.AddAsync(NewContext(), "ann@example.test");
        _bob = await TestUsers.AddAsync(NewContext(), "bob@example.test");
        _board = new Board { Id = Guid.NewGuid(), Name = "Social", Prefix = "SOC", CreatedAt = _time.GetUtcNow() };
        foreach (var (name, category, position) in Column.Defaults)
            _board.Columns.Add(new Column { Id = Guid.NewGuid(), Name = name, Category = category, Position = position });
        _board.Members.Add(new BoardMember { UserId = _lead.Id, Role = BoardRole.Admin, AddedAt = _time.GetUtcNow() });
        foreach (var user in new[] { _ann, _bob })
            _board.Members.Add(new BoardMember { UserId = user.Id, Role = BoardRole.Member, AddedAt = _time.GetUtcNow() });
        var db = NewContext();
        db.Boards.Add(_board);
        await db.SaveChangesAsync();
        _todo = _board.Columns.Single(c => c.Name == "To Do").Id;
        _done = _board.Columns.Single(c => c.Category == ColumnCategory.Done).Id;
    }

    /// <summary>A ticket due on that December day (null: none), created by the lead and assigned to Ann.</summary>
    private async Task<Guid> TicketAsync(string title, int? dueDay, User? assignee = null)
    {
        var r = await As(_lead).PostAsJsonAsync($"/api/boards/{_board.Id}/tickets",
            new { columnId = _todo, title, dueDate = dueDay is { } d ? $"2026-12-{d:D2}" : null });
        var id = (await Json(r)).GetProperty("id").GetGuid();
        await As(_lead).PostAsJsonAsync($"/api/boards/{_board.Id}/tickets/{id}/assignees", new { userId = (assignee ?? _ann).Id });
        return id;
    }

    private async Task<int> Run()
    {
        using var scope = Api.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ReminderProcessor>().ProcessAsync(CancellationToken.None);
    }

    private void At(int day, int hh, int mm = 0) =>
        _time.SetUtcNow(new DateTimeOffset(2026, 12, day, hh, mm, 0, TimeSpan.FromHours(1)).ToUniversalTime());

    private List<EmailMessage> MailsTo(User user) =>
        NewContext().EmailMessages.AsNoTracking().Where(m => m.To == user.Email && m.DedupeKey.StartsWith("reminders:")).OrderBy(m => m.CreatedAt).ToList();

    private async Task SetDueAsync(Guid ticket, int day)
    {
        var current = await Json(await As(_lead).GetAsync($"/api/boards/{_board.Id}/tickets/{ticket}"));
        await As(_lead).PutAsJsonAsync($"/api/boards/{_board.Id}/tickets/{ticket}", new
        {
            title = current.GetProperty("title").GetString(), description = "", dueDate = $"2026-12-{day:D2}",
            version = current.GetProperty("version").GetUInt32(),
        });
    }

    [Fact]
    public async Task One_email_lists_whats_due_tomorrow_today_and_overdue()
    {
        await SetUpAsync();
        await TicketAsync("Tomorrow", 12);
        await TicketAsync("Today", 11);
        await TicketAsync("Late", 9);
        await TicketAsync("Long forgotten", 1); // more than a week ago: no reminder
        await TicketAsync("Next week", 18);
        await TicketAsync("No date", null);

        Assert.Equal(1, await Run());

        var mail = Assert.Single(MailsTo(_ann));
        Assert.Equal("3 tickets need your attention", mail.Subject);
        var body = mail.TextBody;
        Assert.True(body.IndexOf("Overdue:", StringComparison.Ordinal) < body.IndexOf("Due today:", StringComparison.Ordinal)
                    && body.IndexOf("Due today:", StringComparison.Ordinal) < body.IndexOf("Due tomorrow:", StringComparison.Ordinal));
        Assert.Contains("SOC-003 Late (due 9 Dec 2026): https://kanban.example.test/b/SOC/SOC-003", body);
        Assert.Contains("SOC-002 Today: https://kanban.example.test/b/SOC/SOC-002", body);
        Assert.Contains("SOC-001 Tomorrow", body);
        Assert.DoesNotContain("Long forgotten", body);
        Assert.DoesNotContain("Next week", body);
        Assert.Equal(3, NewContext().SentReminders.Count());
        Assert.Empty(MailsTo(_lead)); // the creator watches but didn't ask for reminders on watched tickets
    }

    [Fact]
    public async Task Each_reminder_goes_once_and_the_next_day_brings_the_next_kind()
    {
        await SetUpAsync();
        await TicketAsync("Launch", 12);
        await Run();
        Assert.Equal(0, await Run());
        Assert.Equal("Due tomorrow: SOC-001 Launch", Assert.Single(MailsTo(_ann)).Subject);

        At(12, 7);
        await Run();
        At(13, 7);
        await Run();
        At(14, 7);
        await Run();

        Assert.Equal(new[] { "Due tomorrow: SOC-001 Launch", "Due today: SOC-001 Launch", "Overdue: SOC-001 Launch" }, MailsTo(_ann).Select(m => m.Subject));
    }

    [Fact]
    public async Task A_new_due_date_arms_the_reminders_again()
    {
        await SetUpAsync();
        var id = await TicketAsync("Launch", 11);
        await Run();

        await SetDueAsync(id, 12);
        await Run();
        await SetDueAsync(id, 11); // back to a date it was reminded about
        await Run();

        Assert.Equal(new[] { "Due today: SOC-001 Launch", "Due tomorrow: SOC-001 Launch" }, MailsTo(_ann).Select(m => m.Subject));
    }

    [Fact]
    public async Task Done_and_archived_tickets_and_archived_boards_get_nothing()
    {
        await SetUpAsync();
        var done = await TicketAsync("Done", 11);
        var archived = await TicketAsync("Archived", 11);
        await As(_lead).PostAsJsonAsync($"/api/boards/{_board.Id}/tickets/{done}/move", new { columnId = _done });
        await As(_lead).PostAsync($"/api/boards/{_board.Id}/tickets/{archived}/archive", null);

        Assert.Equal(0, await Run());

        await TicketAsync("On an archived board", 11);
        var db = NewContext();
        db.Boards.Single(b => b.Id == _board.Id).IsArchived = true;
        await db.SaveChangesAsync();
        Assert.Equal(0, await Run());
        Assert.Empty(NewContext().SentReminders);
    }

    [Fact]
    public async Task Watchers_only_when_they_ask_and_each_kind_can_be_switched_off()
    {
        await SetUpAsync();
        var id = await TicketAsync("Launch", 11);
        await As(_bob).PostAsJsonAsync($"/api/boards/{_board.Id}/tickets/{id}/watchers", new { userId = _bob.Id });
        await As(_bob).PutAsJsonAsync("/api/me/notifications/RemindersForWatched", new { enabled = true });
        await As(_ann).PutAsJsonAsync("/api/me/notifications/DueToday", new { enabled = false });

        await Run();

        Assert.Empty(MailsTo(_ann));
        Assert.Equal("Due today: SOC-001 Launch", Assert.Single(MailsTo(_bob)).Subject);
        Assert.Empty(MailsTo(_lead));
    }

    [Fact]
    public async Task Nothing_before_seven_and_the_day_is_the_workspaces()
    {
        await SetUpAsync();
        At(14, 23, 30); // Monday 23:30 in Brussels, 22:30 UTC
        await TicketAsync("Launch", 15);

        await Run();
        Assert.Equal("Due tomorrow: SOC-001 Launch", Assert.Single(MailsTo(_ann)).Subject);

        At(15, 0, 30); // 00:30 in Brussels on the due date, still the 14th in UTC
        Assert.Equal(0, await Run());
        At(15, 6, 59);
        Assert.Equal(0, await Run());
        At(15, 7);
        await Run();
        Assert.Equal("Due today: SOC-001 Launch", MailsTo(_ann).Last().Subject);
    }

    [Fact]
    public async Task Someone_without_an_email_address_gets_the_reminder_under_the_bell_only()
    {
        await SetUpAsync();
        await TicketAsync("Launch", 11);
        await NewContext().Users.Where(u => u.Id == _ann.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.Email, (string?)null));

        Assert.Equal(0, await Run());
        Assert.Single(NewContext().SentReminders);
        Assert.Equal("Due today", Assert.Single(NewContext().InboxItems.Where(i => i.RecipientId == _ann.Id && i.Event == NotificationEvent.DueToday)).Text);

        // Delivered under the bell (#95): an address added later brings no late email.
        await NewContext().Users.Where(u => u.Id == _ann.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.Email, _ann.Email));
        await Run();
        Assert.Empty(MailsTo(_ann));
    }

    [Fact]
    public async Task People_who_cant_see_the_board_get_nothing_and_parallel_passes_send_once()
    {
        await SetUpAsync();
        await TicketAsync("For Bob", 11, _bob);
        await TicketAsync("For Ann", 11);
        var db = NewContext();
        db.Users.Single(u => u.Id == _bob.Id).IsDisabled = true;
        await db.SaveChangesAsync();

        var results = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Run()));

        Assert.Equal(1, results.Sum());
        Assert.Single(MailsTo(_ann));
        Assert.Empty(MailsTo(_bob));
    }

    [Fact]
    public async Task A_ticket_deleted_while_the_reminders_go_out_gets_none()
    {
        await SetUpAsync();
        var (gone, forBob, stays) = (await TicketAsync("Gone", 11), await TicketAsync("Gone too", 11, _bob), await TicketAsync("Stays", 11));

        // The pass has read the tickets, and waits for who wants which reminder.
        var queued = await WhileWaitingAsync(db => db.Database.ExecuteSqlAsync($"LOCK TABLE \"NotificationDefaults\" IN ACCESS EXCLUSIVE MODE"), Run,
            db => db.Tickets.Where(t => t.Id == gone || t.Id == forBob).ExecuteUpdateAsync(s => s.SetProperty(t => t.DeletedAt, _time.GetUtcNow())));

        Assert.Equal(1, queued);
        Assert.Equal("Due today: SOC-003 Stays", Assert.Single(MailsTo(_ann)).Subject);
        Assert.Empty(MailsTo(_bob));
        Assert.Equal([stays], NewContext().SentReminders.Select(r => r.TicketId).ToList());
        Assert.DoesNotContain(NewContext().InboxItems.IgnoreQueryFilters().ToList(), i => i.Event == NotificationEvent.DueToday && i.TicketId != stays);
    }
}
