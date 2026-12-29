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

/// <summary>business-rules#Notifications: recipients, the actor left out, preferences, and one email per person for five minutes of changes.</summary>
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

    private Task<HttpResponseMessage> Move(string column, User? by = null) => Move(_ticket, column, by);
    private async Task<HttpResponseMessage> Move(Guid ticket, string column, User? by = null)
    {
        var r = await As(by ?? _mover).PostAsJsonAsync($"/api/boards/{_board.Id}/tickets/{ticket}/move", new { columnId = _columns[column] });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return r;
    }

    /// <summary>Another ticket of the mover's in To Do, watched by these people too.</summary>
    private async Task<Guid> AddTicket(string title, params User[] watchers)
    {
        var id = (await Json(await As(_mover).PostAsJsonAsync($"/api/boards/{_board.Id}/tickets",
            new { columnId = _columns["To Do"], title }))).GetProperty("id").GetGuid();
        foreach (var user in watchers)
            await As(user).PostAsJsonAsync($"/api/boards/{_board.Id}/tickets/{id}/watchers", new { userId = user.Id });
        return id;
    }

    private async Task<int> DigestAfterWindow()
    {
        _time.Advance(NotificationDigestProcessor.Window);
        return await Digest();
    }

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
    public async Task Three_tickets_moved_within_a_minute_share_one_email_per_watcher()
    {
        await SetUpAsync();
        var newsletter = await AddTicket("Newsletter", _ann, _bob);
        var poster = await AddTicket("Poster", _ann);

        await Move("Done");
        _time.Advance(TimeSpan.FromSeconds(20));
        await Move(newsletter, "Review");
        _time.Advance(TimeSpan.FromSeconds(1));
        await Move(newsletter, "Done");
        _time.Advance(TimeSpan.FromSeconds(19));
        await Move(poster, "Done");

        _time.Advance(TimeSpan.FromMinutes(4)); // 4 min 40 s after the first move: still collecting
        Assert.Equal(0, await Digest());
        _time.Advance(TimeSpan.FromSeconds(20)); // five minutes after the first move, less for the others: they go along
        Assert.Equal(2, await Digest());

        Assert.Empty(MailsTo(_mover));
        var ann = Assert.Single(MailsTo(_ann));
        Assert.Equal("3 tickets updated", ann.Subject);
        // Each ticket with its own changes and link under it, in the order things happened.
        Assert.Contains("""
            There are updates to 3 tickets:

            SOC-001 Launch campaign
            - mover moved it from To Do to Done (10:00)
            https://kanban.example.test/b/SOC/SOC-001

            SOC-002 Newsletter
            - mover moved it from To Do to Review (10:00)
            - mover moved it from Review to Done (10:00)
            https://kanban.example.test/b/SOC/SOC-002

            SOC-003 Poster
            - mover moved it from To Do to Done (10:00)
            https://kanban.example.test/b/SOC/SOC-003

            Open Marketing Kanban: https://kanban.example.test/
            """.ReplaceLineEndings("\n"), ann.TextBody);
        Assert.Contains("You get this because you watch these tickets.", ann.TextBody);
        Assert.Contains("href=\"https://kanban.example.test/b/SOC/SOC-002\"", ann.HtmlBody);
        var bob = Assert.Single(MailsTo(_bob));
        Assert.Equal("2 tickets updated", bob.Subject);
        Assert.DoesNotContain("Poster", bob.TextBody); // not a watcher of that one
        Assert.Empty(NewContext().PendingNotifications);
        Assert.Equal(0, await Digest()); // nothing twice
    }

    [Fact]
    public async Task A_change_after_the_email_went_starts_a_new_one()
    {
        await SetUpAsync();
        var other = await AddTicket("Other", _ann);
        await Move("In Progress");
        Assert.Equal(2, await DigestAfterWindow());

        await Move(other, "Review");
        _time.Advance(TimeSpan.FromMinutes(4));
        Assert.Equal(0, await Digest()); // its own five minutes
        _time.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(1, await Digest());

        Assert.Equal(new[] { "SOC-001 Launch campaign", "SOC-002 Other" }, MailsTo(_ann).Select(m => m.Subject).Order());
    }

    [Fact]
    public async Task What_may_not_be_sent_any_more_is_left_out_and_the_rest_still_goes()
    {
        await SetUpAsync();
        var (deleted, unwatched, kept, last) = (await AddTicket("Deleted", _ann), await AddTicket("Unwatched", _ann), await AddTicket("Kept", _ann), await AddTicket("Last", _ann));
        // A ticket on a board Ann leaves before the email goes.
        var web = new Board { Id = Guid.NewGuid(), Name = "Web", Prefix = "WEB", CreatedAt = _time.GetUtcNow(), TicketCounter = 1 };
        var column = new Column { Id = Guid.NewGuid(), Name = "To Do", Category = ColumnCategory.Unstarted, Position = "a0" };
        web.Columns.Add(column);
        var db = NewContext();
        db.Boards.Add(web);
        var lost = new Ticket
        {
            Id = Guid.NewGuid(), BoardId = web.Id, ColumnId = column.Id, Number = 1, Title = "Lost", Position = "a0",
            CreatedById = _mover.Id, ReporterId = _mover.Id, CreatedAt = _time.GetUtcNow(), UpdatedAt = _time.GetUtcNow(),
        };
        db.Tickets.Add(lost);
        foreach (var ticket in new[] { lost.Id, deleted })
            db.PendingNotifications.Add(new PendingNotification
            {
                Id = Guid.NewGuid(), RecipientId = _ann.Id, ActorId = _mover.Id, TicketId = ticket, Event = NotificationEvent.Assigned, Text = "assigned you", CreatedAt = _time.GetUtcNow(),
            });
        await db.SaveChangesAsync();
        foreach (var ticket in new[] { unwatched, kept, last })
            await Move(ticket, "Done");
        await As(_ann).DeleteAsync($"/api/boards/{_board.Id}/tickets/{unwatched}/watchers/{_ann.Id}");
        // Not through the API, which takes the waiting changes along: as if one was saved at that same moment.
        await NewContext().Tickets.Where(t => t.Id == deleted).ExecuteUpdateAsync(s => s.SetProperty(t => t.DeletedAt, _time.GetUtcNow()));

        Assert.Equal(1, await DigestAfterWindow());

        var mail = Assert.Single(MailsTo(_ann));
        Assert.Equal("2 tickets updated", mail.Subject);
        Assert.Contains("Kept", mail.TextBody);
        Assert.Contains("Last", mail.TextBody);
        foreach (var gone in new[] { "Deleted", "Unwatched", "Lost" })
            Assert.DoesNotContain(gone, mail.TextBody + mail.HtmlBody);
        Assert.Empty(NewContext().PendingNotifications.IgnoreQueryFilters());
    }

    [Fact]
    public async Task With_one_ticket_left_the_email_is_about_that_ticket()
    {
        await SetUpAsync();
        var other = await AddTicket("Other", _ann);
        await Move("Done");
        await Move(other, "Done");
        await As(_ann).DeleteAsync($"/api/boards/{_board.Id}/tickets/{_ticket}/watchers/{_ann.Id}");

        await DigestAfterWindow();

        var mail = Assert.Single(MailsTo(_ann));
        Assert.Equal("SOC-002 Other", mail.Subject);
        Assert.Contains("Open SOC-002: https://kanban.example.test/b/SOC/SOC-002", mail.TextBody);
    }

    [Fact]
    public async Task A_long_list_ends_in_a_number_and_what_was_assigned_to_you_comes_first()
    {
        await SetUpAsync();
        for (var i = 1; i <= NotificationDigestProcessor.MaxTickets; i++)
            await Move(await AddTicket($"Watched {i:D2}", _ann), "Done");
        var assigned = await AddTicket("New work");
        await As(_mover).PostAsJsonAsync($"/api/boards/{_board.Id}/tickets/{assigned}/assignees", new { userId = _ann.Id });
        // Assigning makes someone watch: without it, the reason says why they still get this.
        await As(_ann).DeleteAsync($"/api/boards/{_board.Id}/tickets/{assigned}/watchers/{_ann.Id}");

        Assert.Equal(1, await DigestAfterWindow());

        var mail = Assert.Single(MailsTo(_ann));
        var body = mail.TextBody;
        Assert.Equal("26 tickets updated", mail.Subject);
        Assert.True(body.IndexOf("New work", StringComparison.Ordinal) < body.IndexOf("Watched 01", StringComparison.Ordinal));
        Assert.Contains("mover assigned you", body);
        Assert.Contains("Watched 24", body);
        Assert.DoesNotContain("Watched 25", body);
        Assert.Contains("And 1 more ticket\n", body);
        Assert.Contains("You get this because you watch these tickets or were assigned to them.", body);
        Assert.Empty(NewContext().PendingNotifications);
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
    public async Task One_ticket_that_cant_be_sent_doesnt_take_the_others_along()
    {
        await SetUpAsync();
        var (broken, good) = (await AddTicket("Broken", _ann), await AddTicket("Good", _ann));
        await NewContext().Database.ExecuteSqlRawAsync("""
            CREATE FUNCTION refuse_broken() RETURNS trigger LANGUAGE plpgsql AS
            $$ BEGIN IF NEW."TextBody" LIKE '%Broken%' THEN RAISE EXCEPTION 'refused'; END IF; RETURN NEW; END $$;
            CREATE TRIGGER refuse_broken BEFORE INSERT ON "EmailMessages" FOR EACH ROW EXECUTE FUNCTION refuse_broken();
            """);
        await Move("Done");
        await Move(broken, "Done");
        await Move(good, "Done");

        Assert.Equal(1, await DigestAfterWindow()); // Bob's
        Assert.Equal(0, await Digest());
        Assert.Empty(MailsTo(_ann));
        Assert.Equal(3, NewContext().PendingNotifications.Count()); // tried again as one email
        Assert.Equal(2, await Digest()); // the last try: each ticket on its own

        Assert.Equal(new[] { "SOC-001 Launch campaign", "SOC-003 Good" }, MailsTo(_ann).Select(m => m.Subject).Order());
        Assert.Empty(NewContext().PendingNotifications);
    }

    [Fact]
    public async Task Failing_before_its_own_five_minutes_doesnt_cost_a_change_a_try()
    {
        await SetUpAsync();
        var later = await AddTicket("Later", _ann);
        await NewContext().Database.ExecuteSqlRawAsync("""
            CREATE FUNCTION refuse_all() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN RAISE EXCEPTION 'refused'; END $$;
            CREATE TRIGGER refuse_all BEFORE INSERT ON "EmailMessages" FOR EACH ROW EXECUTE FUNCTION refuse_all();
            """);
        await Move("Done");
        _time.Advance(TimeSpan.FromMinutes(4));
        await Move(later, "Done");
        _time.Advance(TimeSpan.FromMinutes(1));

        await Digest();
        await Digest();
        Assert.Equal(2, NewContext().PendingNotifications.Single(n => n.RecipientId == _ann.Id && n.TicketId == _ticket).Attempts);
        Assert.Equal(0, NewContext().PendingNotifications.Single(n => n.RecipientId == _ann.Id && n.TicketId == later).Attempts);

        await NewContext().Database.ExecuteSqlRawAsync("""DROP TRIGGER refuse_all ON "EmailMessages";""");
        await Digest();
        Assert.Equal("SOC-001 Launch campaign", Assert.Single(MailsTo(_ann)).Subject);
        _time.Advance(TimeSpan.FromMinutes(4));
        await Digest();
        Assert.Single(MailsTo(_ann), m => m.Subject == "SOC-002 Later");
        Assert.Empty(NewContext().PendingNotifications);
    }

    [Fact]
    public async Task Changes_that_cant_be_read_dont_hold_up_other_people()
    {
        await SetUpAsync();
        await Move("Done");
        // Ann's is the oldest, so first in line, and of a kind this version doesn't know.
        await NewContext().Database.ExecuteSqlAsync($"""
            UPDATE "PendingNotifications" SET "Event" = 'FromALaterVersion', "CreatedAt" = "CreatedAt" - interval '1 minute' WHERE "RecipientId" = {_ann.Id}
            """);

        Assert.Equal(1, await DigestAfterWindow());

        Assert.Single(MailsTo(_bob));
        Assert.Equal(1, await NewContext().PendingNotifications.CountAsync());
        await Digest();
        await Digest();
        Assert.Equal(0, await NewContext().PendingNotifications.CountAsync()); // given up, like any other that keeps failing
        Assert.Empty(MailsTo(_ann));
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
