using System.Net;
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

/// <summary>business-rules#Notifications: recipients, the actor left out, preferences, and the five-minute bundle.</summary>
[Collection(DatabaseCollection.Name)]
public class NotificationEventTests(PostgresFixture fixture) : DatabaseTestBase(fixture)
{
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

    private User _mover = null!, _ann = null!, _bob = null!, _carol = null!;
    private Board _board = null!;
    private Dictionary<string, Guid> _columns = null!;
    private Guid _ticket;

    /// <summary>Mover creates the ticket (and so watches it); Ann and Bob watch it too; Carol is on the board but doesn't.</summary>
    private async Task SetUpAsync()
    {
        _mover = await TestUsers.AddAsync(NewContext(), "mover@example.test");
        _ann = await TestUsers.AddAsync(NewContext(), "ann@example.test");
        _bob = await TestUsers.AddAsync(NewContext(), "bob@example.test");
        _carol = await TestUsers.AddAsync(NewContext(), "carol@example.test");
        _board = new Board { Id = Guid.NewGuid(), Name = "Social", Prefix = "SOC", CreatedAt = _time.GetUtcNow() };
        foreach (var (name, category, position) in Column.Defaults)
            _board.Columns.Add(new Column { Id = Guid.NewGuid(), Name = name, Category = category, Position = position });
        foreach (var user in new[] { _mover, _ann, _bob, _carol })
            _board.Members.Add(new BoardMember { UserId = user.Id, Role = user == _mover ? BoardRole.Admin : BoardRole.Member, AddedAt = _time.GetUtcNow() });
        var db = NewContext();
        db.Boards.Add(_board);
        await db.SaveChangesAsync();
        _columns = _board.Columns.ToDictionary(c => c.Name, c => c.Id);
        _ticket = (await Json(await As(_mover).PostAsJsonAsync($"/api/boards/{_board.Id}/tickets",
            new { columnId = _columns["To Do"], title = "Launch campaign" }))).GetProperty("id").GetGuid();
        foreach (var user in new[] { _ann, _bob })
            await As(user).PostAsJsonAsync($"/api/boards/{_board.Id}/tickets/{_ticket}/watchers", new { userId = user.Id });
    }

    private Task<HttpResponseMessage> Move(string column, User? by = null) =>
        As(by ?? _mover).PostAsJsonAsync($"/api/boards/{_board.Id}/tickets/{_ticket}/move", new { columnId = _columns[column] });

    private async Task<int> Digest()
    {
        using var scope = Api.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<NotificationDigestProcessor>().ProcessDueAsync(CancellationToken.None);
    }

    private List<EmailMessage> Mails() => NewContext().EmailMessages.AsNoTracking().Where(m => m.DedupeKey.StartsWith("notify:")).ToList();
    private List<EmailMessage> MailsTo(User user) => Mails().Where(m => m.To == user.Email).ToList();

    [Fact]
    public async Task Three_moves_in_a_minute_send_one_email_per_watcher_and_none_to_the_mover()
    {
        await SetUpAsync();

        await Move("In Progress");
        _time.Advance(TimeSpan.FromSeconds(20));
        await Move("Review");
        _time.Advance(TimeSpan.FromSeconds(20));
        await Move("Done");

        _time.Advance(TimeSpan.FromMinutes(4)); // 4 min 40 s after the first move: still collecting
        Assert.Equal(0, await Digest());
        Assert.Empty(Mails());

        _time.Advance(TimeSpan.FromSeconds(20));
        Assert.Equal(2, await Digest());

        var mails = Mails();
        Assert.Equal(new[] { _ann.Email, _bob.Email }.Order(), mails.Select(m => m.To).Order());
        Assert.Empty(MailsTo(_mover));
        Assert.Empty(MailsTo(_carol)); // not a watcher
        var mail = mails[0];
        Assert.Equal("SOC-001 Launch campaign", mail.Subject);
        Assert.Contains("3 updates to SOC-001 Launch campaign", mail.TextBody);
        Assert.Contains("mover moved it from To Do to In Progress", mail.TextBody);
        Assert.Contains("mover moved it from In Progress to Review", mail.TextBody);
        Assert.Contains("mover moved it from Review to Done", mail.TextBody);
        Assert.Contains("https://kanban.example.test/b/SOC/SOC-001", mail.TextBody);
        Assert.Empty(NewContext().PendingNotifications);
        Assert.Equal(0, await Digest()); // nothing twice
    }

    [Fact]
    public async Task A_change_after_the_email_went_starts_a_new_one_and_tickets_never_share_an_email()
    {
        await SetUpAsync();
        await Move("In Progress");
        _time.Advance(NotificationDigestProcessor.Window);
        await Digest();
        var other = (await Json(await As(_mover).PostAsJsonAsync($"/api/boards/{_board.Id}/tickets",
            new { columnId = _columns["To Do"], title = "Other" }))).GetProperty("id").GetGuid();
        await As(_ann).PostAsJsonAsync($"/api/boards/{_board.Id}/tickets/{other}/watchers", new { userId = _ann.Id });

        await Move("Review");
        await As(_mover).PostAsJsonAsync($"/api/boards/{_board.Id}/tickets/{other}/move", new { columnId = _columns["Review"] });
        _time.Advance(NotificationDigestProcessor.Window);
        await Digest();

        var annMails = MailsTo(_ann);
        Assert.Equal(3, annMails.Count);
        Assert.Single(annMails, m => m.Subject == "SOC-002 Other");
        Assert.Equal(2, annMails.Count(m => m.Subject == "SOC-001 Launch campaign"));
    }

    [Fact]
    public async Task Assigned_goes_to_the_new_assignee_only()
    {
        await SetUpAsync();

        await As(_mover).PostAsJsonAsync($"/api/boards/{_board.Id}/tickets/{_ticket}/assignees", new { userId = _carol.Id });
        await As(_mover).PostAsJsonAsync($"/api/boards/{_board.Id}/tickets/{_ticket}/assignees", new { userId = _mover.Id }); // themselves
        _time.Advance(NotificationDigestProcessor.Window);
        await Digest();

        var mail = Assert.Single(Mails());
        Assert.Equal(_carol.Email, mail.To);
        Assert.Contains("mover assigned you", mail.TextBody);
    }

    [Fact]
    public async Task The_new_assignee_of_a_lane_drag_is_told_too()
    {
        await SetUpAsync();

        await As(_mover).PostAsJsonAsync($"/api/boards/{_board.Id}/tickets/{_ticket}/move",
            new { columnId = _columns["To Do"], lane = new { from = (Guid?)null, to = _carol.Id } });
        _time.Advance(NotificationDigestProcessor.Window);
        await Digest();

        Assert.Contains("assigned you", Assert.Single(MailsTo(_carol)).TextBody);
    }

    [Fact]
    public async Task Due_date_changes_and_comments_reach_the_watchers_but_not_the_one_who_made_them()
    {
        await SetUpAsync();
        var version = (await Json(await As(_ann).GetAsync($"/api/boards/{_board.Id}/tickets/{_ticket}"))).GetProperty("version").GetUInt32();

        await As(_ann).PutAsJsonAsync($"/api/boards/{_board.Id}/tickets/{_ticket}",
            new { title = "Launch campaign", description = "", dueDate = "2026-12-18", version });
        await As(_ann).PostAsJsonAsync($"/api/boards/{_board.Id}/tickets/{_ticket}/comments",
            new { body = "<p>Moved to <strong>Friday</strong> &amp; told the client.</p>" });
        _time.Advance(NotificationDigestProcessor.Window);
        await Digest();

        Assert.Empty(MailsTo(_ann));
        foreach (var user in new[] { _mover, _bob })
        {
            var body = Assert.Single(MailsTo(user)).TextBody;
            Assert.Contains("ann set the due date to 18 Dec 2026", body);
            Assert.Contains("ann commented: “Moved to Friday & told the client.”", body);
        }
    }

    [Fact]
    public async Task Preferences_decide_who_gets_what()
    {
        await SetUpAsync();
        var admin = await TestUsers.AddAsync(NewContext(), "admin@example.test", WorkspaceRole.Admin);
        await As(admin).PutAsJsonAsync("/api/settings/notifications/StatusChanged", new { enabled = false });
        await As(_bob).PutAsJsonAsync("/api/me/notifications/StatusChanged", new { enabled = true });
        await As(_ann).PutAsJsonAsync("/api/me/notifications/Commented", new { enabled = false });

        await Move("In Progress");
        await As(_mover).PostAsJsonAsync($"/api/boards/{_board.Id}/tickets/{_ticket}/comments", new { body = "<p>Hi</p>" });
        _time.Advance(NotificationDigestProcessor.Window);
        await Digest();

        Assert.Empty(MailsTo(_ann)); // status changes off by default, comments off by choice
        var bob = Assert.Single(MailsTo(_bob)).TextBody;
        Assert.Contains("moved it from To Do to In Progress", bob);
        Assert.Contains("commented", bob);
    }

    [Fact]
    public async Task Nobody_is_emailed_about_a_board_they_left_a_deleted_ticket_or_while_disabled()
    {
        await SetUpAsync();
        await Move("In Progress");

        await As(_mover).DeleteAsync($"/api/boards/{_board.Id}/members/{_ann.Id}");
        var db = NewContext();
        db.Users.Single(u => u.Id == _bob.Id).IsDisabled = true;
        await db.SaveChangesAsync();
        _time.Advance(NotificationDigestProcessor.Window);
        await Digest();

        Assert.Empty(Mails());
        Assert.Empty(NewContext().PendingNotifications);

        // A ticket deleted before the digest takes its pending changes along.
        var enabled = NewContext();
        enabled.Users.Single(u => u.Id == _bob.Id).IsDisabled = false;
        await enabled.SaveChangesAsync();
        await Move("Review");
        Assert.NotEmpty(NewContext().PendingNotifications);
        await As(_mover).DeleteAsync($"/api/boards/{_board.Id}/tickets/{_ticket}");
        Assert.Empty(NewContext().PendingNotifications);
    }

    [Fact]
    public async Task A_refused_change_queues_nothing()
    {
        await SetUpAsync();
        var version = (await Json(await As(_ann).GetAsync($"/api/boards/{_board.Id}/tickets/{_ticket}"))).GetProperty("version").GetUInt32();
        await Move("In Progress");
        Assert.NotEmpty(NewContext().PendingNotifications);
        var before = NewContext().PendingNotifications.Count();

        var stale = await As(_ann).PutAsJsonAsync($"/api/boards/{_board.Id}/tickets/{_ticket}",
            new { title = "Launch campaign", description = "", dueDate = "2026-12-18", version });

        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Equal(before, NewContext().PendingNotifications.Count());
    }

    [Fact]
    public async Task Unwatching_or_switching_off_before_the_email_goes_drops_those_changes()
    {
        await SetUpAsync();
        await Move("In Progress");
        await As(_mover).PostAsJsonAsync($"/api/boards/{_board.Id}/tickets/{_ticket}/comments", new { body = "<p>Hi</p>" });

        await As(_bob).DeleteAsync($"/api/boards/{_board.Id}/tickets/{_ticket}/watchers/{_bob.Id}");
        await As(_ann).PutAsJsonAsync("/api/me/notifications/Commented", new { enabled = false });
        _time.Advance(NotificationDigestProcessor.Window);
        await Digest();

        Assert.Empty(MailsTo(_bob));
        var ann = Assert.Single(MailsTo(_ann)).TextBody;
        Assert.Contains("moved it", ann);
        Assert.DoesNotContain("commented", ann);
        Assert.Empty(NewContext().PendingNotifications);
    }

    [Fact]
    public async Task A_group_that_keeps_failing_is_dropped_after_three_passes()
    {
        await SetUpAsync();
        await Move("In Progress");
        _time.Advance(NotificationDigestProcessor.Window);
        // Rendering needs the workspace; without it every group fails.
        var db = NewContext();
        var workspace = db.Workspaces.Single();
        db.Workspaces.Remove(workspace);
        await db.SaveChangesAsync();

        await Digest();
        await Digest();
        Assert.NotEmpty(NewContext().PendingNotifications); // retried
        await Digest();

        Assert.Empty(NewContext().PendingNotifications); // given up: it can't block the queue for ever
        Assert.Empty(Mails());
    }

    [Fact]
    public void Excerpts_never_split_an_emoji()
    {
        var excerpt = TicketNotifier.Excerpt("<p>" + new string('x', 198) + "😀 and more</p>");
        Assert.False(char.IsHighSurrogate(excerpt[^2]), "a lone high surrogate before the ellipsis");
        Assert.EndsWith("…", excerpt);
    }

    [Theory]
    [InlineData("<p>Hello <em>there</em></p><ul><li><p>one</p></li></ul>", "Hello there one")]
    [InlineData("<p>a &lt;b&gt; &amp; c</p>", "a <b> & c")]
    public void Comment_excerpts_are_plain_text(string html, string expected)
    {
        Assert.Equal(expected, TicketNotifier.Excerpt(html));
    }

    [Fact]
    public void Long_comment_excerpts_are_cut()
    {
        var excerpt = TicketNotifier.Excerpt("<p>" + new string('x', 500) + "</p>");
        Assert.Equal(200, excerpt.Length);
        Assert.EndsWith("…", excerpt);
    }
}
