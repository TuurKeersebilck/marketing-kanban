using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MarketingKanban.Application.Notifications;
using MarketingKanban.Application.Realtime;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;
using MarketingKanban.Tests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace MarketingKanban.Tests.Notifications;

/// <summary>business-rules#In-app notifications (#95): who gets what under the bell, reading, visibility, cleanup, the live signal.</summary>
[Collection(DatabaseCollection.Name)]
public class InboxTests(PostgresFixture fixture) : DatabaseTestBase(fixture)
{
    // Friday 11 Dec 2026, 10:00 in Brussels.
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 11, 9, 0, 0, TimeSpan.Zero));
    private readonly RecordingInboxEvents _rang = new();

    private sealed class RecordingInboxEvents : IInboxEvents
    {
        public ConcurrentQueue<Guid> Users { get; } = new();

        public Task ChangedAsync(IReadOnlyCollection<Guid> userIds, CancellationToken ct = default)
        {
            foreach (var u in userIds)
                Users.Enqueue(u);
            return Task.CompletedTask;
        }
    }

    private sealed class Factory(string cs, TimeProvider time, IInboxEvents events) : ApiFactory(cs)
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureServices(services =>
            {
                services.AddTestAuthentication();
                services.AddSingleton(time);
                services.AddSingleton(events);
            });
        }
    }

    private Factory? _api;
    private Factory Api => _api ??= CreateApi(cs => new Factory(cs, _time, _rang));
    private HttpClient As(User user) => Api.CreateClient().As(user.Id);

    private static async Task<JsonElement> Json(HttpResponseMessage r) =>
        JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement;

    private User _author = null!, _watcher = null!, _carol = null!;
    private Board _board = null!;
    private Guid _ticket, _todo;

    /// <summary>Author creates the ticket (and watches it); Watcher watches it too; Carol is on the board but doesn't watch.</summary>
    private async Task SetUpAsync()
    {
        _author = await TestUsers.AddAsync(NewContext(), "author@example.test");
        _watcher = await TestUsers.AddAsync(NewContext(), "watcher@example.test");
        _carol = await TestUsers.AddAsync(NewContext(), "carol@example.test");
        _board = new Board { Id = Guid.NewGuid(), Name = "Social", Prefix = "SOC", CreatedAt = _time.GetUtcNow() };
        foreach (var (name, category, position) in Column.Defaults)
            _board.Columns.Add(new Column { Id = Guid.NewGuid(), Name = name, Category = category, Position = position });
        foreach (var user in new[] { _author, _watcher, _carol })
            _board.Members.Add(new BoardMember { UserId = user.Id, Role = BoardRole.Member, AddedAt = _time.GetUtcNow() });
        var db = NewContext();
        db.Boards.Add(_board);
        await db.SaveChangesAsync();
        _todo = _board.Columns.Single(c => c.Name == "To Do").Id;
        _ticket = await TicketAsync("Launch campaign");
        await As(_watcher).PostAsJsonAsync($"/api/boards/{_board.Id}/tickets/{_ticket}/watchers", new { userId = _watcher.Id });
    }

    private async Task<Guid> TicketAsync(string title, string? dueDate = null) =>
        (await Json(await As(_author).PostAsJsonAsync($"/api/boards/{_board.Id}/tickets",
            new { columnId = _todo, title, dueDate }))).GetProperty("id").GetGuid();

    private Task<HttpResponseMessage> Comment(string body, Guid? ticket = null, User? by = null) =>
        As(by ?? _author).PostAsJsonAsync($"/api/boards/{_board.Id}/tickets/{ticket ?? _ticket}/comments", new { body });

    private async Task<JsonElement> Inbox(User user)
    {
        var r = await As(user).GetAsync("/api/me/inbox");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return await Json(r);
    }

    private static List<JsonElement> Items(JsonElement inbox) => inbox.GetProperty("items").EnumerateArray().ToList();

    private async Task SwitchOffEmailAsync(User user, NotificationEvent e)
    {
        await using var db = NewContext();
        db.Set<UserNotificationPreference>().Add(new UserNotificationPreference { UserId = user.Id, Event = e, Enabled = false });
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task A_comment_reaches_every_watcher_under_the_bell_also_with_the_email_off_but_never_the_author()
    {
        await SetUpAsync();
        await SwitchOffEmailAsync(_watcher, NotificationEvent.Commented);

        Assert.Equal(HttpStatusCode.Created, (await Comment("<p>Looks <b>good</b></p>")).StatusCode);

        var inbox = await Inbox(_watcher);
        Assert.Equal(1, inbox.GetProperty("unread").GetInt32());
        var item = Assert.Single(Items(inbox));
        Assert.Equal("Commented", item.GetProperty("event").GetString());
        Assert.Equal("commented: “Looks good”", item.GetProperty("text").GetString());
        Assert.Equal(_author.DisplayName, item.GetProperty("actor").GetProperty("displayName").GetString());
        Assert.Equal("SOC-001", item.GetProperty("ticketKey").GetString());
        Assert.Equal("SOC", item.GetProperty("boardPrefix").GetString());
        Assert.Equal("Launch campaign", item.GetProperty("ticketTitle").GetString());
        Assert.False(item.GetProperty("read").GetBoolean());
        // Email off: nothing queued for the digest.
        Assert.Empty(NewContext().PendingNotifications.Where(p => p.RecipientId == _watcher.Id));

        Assert.Empty(Items(await Inbox(_author)));
        Assert.Empty(Items(await Inbox(_carol))); // doesn't watch
    }

    [Fact]
    public async Task A_mentioned_watcher_gets_only_the_mention_under_the_bell_and_the_comment_by_email_when_mention_emails_are_off()
    {
        await SetUpAsync();
        await SwitchOffEmailAsync(_watcher, NotificationEvent.Mentioned);

        await Comment($"<p><span data-type=\"mention\" data-id=\"{_watcher.Id}\">@x</span> and <span data-type=\"mention\" data-id=\"{_carol.Id}\">@y</span></p>");

        Assert.Equal(["Mentioned"], Items(await Inbox(_watcher)).Select(i => i.GetProperty("event").GetString()));
        Assert.Equal(["Mentioned"], Items(await Inbox(_carol)).Select(i => i.GetProperty("event").GetString()));
        var pending = NewContext().PendingNotifications.Where(p => p.RecipientId == _watcher.Id).Select(p => p.Event).ToList();
        Assert.Equal([NotificationEvent.Commented], pending);
    }

    [Fact]
    public async Task Opening_one_reads_every_notification_about_that_ticket_and_only_that_ticket()
    {
        await SetUpAsync();
        var other = await TicketAsync("Other");
        await As(_watcher).PostAsJsonAsync($"/api/boards/{_board.Id}/tickets/{other}/watchers", new { userId = _watcher.Id });
        await Comment("<p>One</p>");
        _time.Advance(TimeSpan.FromMinutes(1));
        await Comment("<p>Two</p>");
        _time.Advance(TimeSpan.FromMinutes(1));
        await Comment("<p>Elsewhere</p>", other);

        var items = Items(await Inbox(_watcher));
        Assert.Equal(["commented: “Elsewhere”", "commented: “Two”", "commented: “One”"], items.Select(i => i.GetProperty("text").GetString()));
        var two = items[1].GetProperty("id").GetGuid();

        Assert.Equal(HttpStatusCode.NoContent, (await As(_watcher).PostAsync($"/api/me/inbox/{two}/read", null)).StatusCode);

        var after = await Inbox(_watcher);
        Assert.Equal(1, after.GetProperty("unread").GetInt32());
        Assert.Equal([false, true, true], Items(after).Select(i => i.GetProperty("read").GetBoolean()));
    }

    [Fact]
    public async Task Someone_elses_notification_is_not_found_and_read_all_reads_only_your_own()
    {
        await SetUpAsync();
        await Comment($"<p><span data-type=\"mention\" data-id=\"{_carol.Id}\">@c</span></p>");
        var carols = Items(await Inbox(_carol)).Single().GetProperty("id").GetGuid();

        var r = await As(_watcher).PostAsync($"/api/me/inbox/{carols}/read", null);
        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
        Assert.Equal("NOTIFICATION_NOT_FOUND", (await Json(r)).GetProperty("code").GetString());

        Assert.Equal(HttpStatusCode.NoContent, (await As(_watcher).PostAsync("/api/me/inbox/read-all", null)).StatusCode);
        Assert.Equal(0, (await Inbox(_watcher)).GetProperty("unread").GetInt32());
        Assert.Equal(1, (await Inbox(_carol)).GetProperty("unread").GetInt32());
    }

    [Fact]
    public async Task Someone_removed_from_the_board_no_longer_sees_or_counts_its_notifications()
    {
        await SetUpAsync();
        await Comment("<p>Hi</p>");
        Assert.Equal(1, (await Inbox(_watcher)).GetProperty("unread").GetInt32());

        await using (var db = NewContext())
            await db.BoardMembers.Where(m => m.UserId == _watcher.Id && m.BoardId == _board.Id).ExecuteDeleteAsync();

        var inbox = await Inbox(_watcher);
        Assert.Equal(0, inbox.GetProperty("unread").GetInt32());
        Assert.Empty(Items(inbox));
    }

    [Fact]
    public async Task A_watcher_who_lost_the_board_gets_nothing_so_nothing_from_that_time_shows_up_on_return()
    {
        await SetUpAsync();
        await using (var db = NewContext()) // the watch stays (as for a demoted admin), the membership goes
            await db.BoardMembers.Where(m => m.UserId == _watcher.Id && m.BoardId == _board.Id).ExecuteDeleteAsync();

        await Comment("<p>While you were away</p>");

        Assert.Empty(NewContext().InboxItems.Where(i => i.RecipientId == _watcher.Id));
        Assert.Empty(NewContext().PendingNotifications.Where(p => p.RecipientId == _watcher.Id));
    }

    [Fact]
    public async Task The_cleanup_removes_notifications_older_than_thirty_days_read_or_not()
    {
        await SetUpAsync();
        await Comment("<p>Old</p>");
        _time.Advance(TimeSpan.FromDays(InboxItem.RetentionDays - 1));
        await Comment("<p>Newer</p>");
        _time.Advance(TimeSpan.FromDays(1) + TimeSpan.FromMinutes(1));

        using (var scope = Api.Services.CreateScope())
            Assert.Equal(1, await scope.ServiceProvider.GetRequiredService<InboxService>().CleanupAsync(CancellationToken.None));

        Assert.Equal(["commented: “Newer”"], Items(await Inbox(_watcher)).Select(i => i.GetProperty("text").GetString()));
    }

    [Fact]
    public async Task The_bell_rings_live_for_the_recipients_after_a_change_and_not_for_a_refused_one()
    {
        await SetUpAsync();
        _rang.Users.Clear();

        Assert.Equal(HttpStatusCode.BadRequest, (await Comment("<p> </p>")).StatusCode);
        Assert.Empty(_rang.Users);

        await Comment("<p>Hi</p>");
        Assert.Equal([_watcher.Id], _rang.Users.ToArray());

        _rang.Users.Clear();
        await As(_watcher).PostAsync("/api/me/inbox/read-all", null);
        Assert.Equal([_watcher.Id], _rang.Users.ToArray()); // their other tabs
    }

    [Fact]
    public async Task Reminders_go_under_the_bell_once_also_when_that_reminder_email_is_off()
    {
        await SetUpAsync();
        var due = await TicketAsync("Due today", "2026-12-11");
        await As(_author).PostAsJsonAsync($"/api/boards/{_board.Id}/tickets/{due}/assignees", new { userId = _carol.Id });
        await SwitchOffEmailAsync(_carol, NotificationEvent.DueToday);
        _rang.Users.Clear();

        using (var scope = Api.Services.CreateScope())
            Assert.Equal(0, await scope.ServiceProvider.GetRequiredService<ReminderProcessor>().ProcessAsync(CancellationToken.None));
        using (var scope = Api.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<ReminderProcessor>().ProcessAsync(CancellationToken.None); // a second pass adds nothing

        var reminders = Items(await Inbox(_carol)).Where(i => i.GetProperty("event").GetString() == "DueToday").ToList();
        var reminder = Assert.Single(reminders);
        Assert.Equal("Due today", reminder.GetProperty("text").GetString());
        Assert.Equal(JsonValueKind.Null, reminder.GetProperty("actor").ValueKind);
        Assert.Empty(NewContext().EmailMessages.Where(m => m.To == _carol.Email && m.DedupeKey.StartsWith("reminders:")));
        Assert.Contains(_carol.Id, _rang.Users);
    }
}
