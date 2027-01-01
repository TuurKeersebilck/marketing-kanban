using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using MarketingKanban.Api.Authorization;
using MarketingKanban.Application.Calendars;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;
using MarketingKanban.Tests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace MarketingKanban.Tests.Calendars;

/// <summary>Due dates in someone's own calendar (#260): what is in the feed, what leaves it, and when its address stops.</summary>
[Collection(DatabaseCollection.Name)]
public class CalendarFeedTests(PostgresFixture fixture) : DatabaseTestBase(fixture)
{
    private sealed class Factory(string cs) : ApiFactory(cs)
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureServices(services =>
            {
                services.AddTestAuthentication();
                services.AddSingleton<TimeProvider>(new FakeTimeProvider(new DateTimeOffset(2027, 1, 4, 9, 30, 0, TimeSpan.Zero)));
            });
        }
    }

    private Factory? _api;
    private Factory Api => _api ??= CreateApi(cs => new Factory(cs));
    private HttpClient As(User user) => Api.CreateClient().As(user.Id);

    private static async Task<JsonElement> Json(HttpResponseMessage r) => JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement;

    private User _admin = null!, _ann = null!, _bob = null!;
    private Board _board = null!;

    private async Task SetUpAsync()
    {
        _admin = await TestUsers.AddAsync(NewContext(), "admin@example.test", WorkspaceRole.Admin);
        _ann = await TestUsers.AddAsync(NewContext(), "ann@example.test");
        _bob = await TestUsers.AddAsync(NewContext(), "bob@example.test");
        _board = await BoardAsync("Secret board", "SEC", _ann, _bob);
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

    private static async Task Ok(Task<HttpResponseMessage> request)
    {
        var r = await request;
        Assert.True(r.IsSuccessStatusCode, $"{r.RequestMessage!.Method} {r.RequestMessage.RequestUri}: {r.StatusCode} {await r.Content.ReadAsStringAsync()}");
    }

    private async Task<Guid> TicketAsync(string title, string? due, User? assignee = null, Board? board = null, string column = "To Do")
    {
        board ??= _board;
        var r = await As(_admin).PostAsJsonAsync($"/api/boards/{board.Id}/tickets", new { columnId = ColumnId(column, board), title, dueDate = due });
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var id = (await Json(r)).GetProperty("id").GetGuid();
        await Ok(As(_admin).PostAsJsonAsync($"/api/boards/{board.Id}/tickets/{id}/assignees", new { userId = (assignee ?? _ann).Id }));
        return id;
    }

    private Guid ColumnId(string name, Board? board = null) => (board ?? _board).Columns.Single(c => c.Name == name).Id;
    private string TicketUrl(Guid id) => $"/api/boards/{_board.Id}/tickets/{id}";

    private async Task ChangeAsync(Guid id, string title, string? dueDate, string description = "")
    {
        var version = (await Json(await As(_admin).GetAsync(TicketUrl(id)))).GetProperty("version").GetUInt32();
        await Ok(As(_admin).PutAsJsonAsync(TicketUrl(id), new { title, description, dueDate, version }));
    }

    private async Task<Guid> SessionAsync(User user)
    {
        var session = new UserSession { Id = Guid.NewGuid(), UserId = user.Id, CreatedAt = DateTimeOffset.UtcNow, LastSeenAt = DateTimeOffset.UtcNow };
        var db = NewContext();
        db.UserSessions.Add(session);
        await db.SaveChangesAsync();
        return session.Id;
    }

    private Task<HttpResponseMessage> MakeAsync(User user, Guid? session)
    {
        var client = As(user);
        if (session is { } id)
            client.DefaultRequestHeaders.Add(TestAuthentication.SessionHeader, id.ToString());
        return client.PostAsync("/api/me/calendar-feed", null);
    }

    /// <summary>The path of a new address.</summary>
    private async Task<string> AddressAsync(User user)
    {
        var r = await MakeAsync(user, await SessionAsync(user));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal("no-store", r.Headers.CacheControl!.ToString());
        var address = new Uri((await Json(r)).GetProperty("address").GetString()!);
        Assert.StartsWith("https://kanban.example.test/api/calendar/feed/", address.AbsoluteUri);
        return address.AbsolutePath;
    }

    /// <summary>Like a calendar: not signed in, and without the header the app sends.</summary>
    private HttpClient Calendar()
    {
        var client = Api.CreateClient();
        client.DefaultRequestHeaders.Clear();
        return client;
    }

    private async Task<string> ReadAsync(string path)
    {
        var r = await Calendar().GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return await r.Content.ReadAsStringAsync();
    }

    private async Task<string[]> TitlesAsync(string path) =>
        (await ReadAsync(path)).Split("\r\n").Where(l => l.StartsWith("SUMMARY:", StringComparison.Ordinal)).Select(l => l["SUMMARY:".Length..]).ToArray();

    private async Task GoneAsync(string path)
    {
        var r = await Calendar().GetAsync(path);
        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
        Assert.Equal("{\"code\":\"CALENDAR_FEED_NOT_FOUND\",\"message\":\"This calendar doesn't exist any more.\"}", await r.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task The_title_and_the_date_are_all_it_gives()
    {
        await SetUpAsync();
        var second = await TicketAsync("Newsletter", "2027-02-28");
        var first = await TicketAsync("Flyer", "2027-01-31");
        await ChangeAsync(first, "Flyer", "2027-01-31", "<p>Budget</p>");
        var address = await AddressAsync(_ann);

        var r = await Calendar().GetAsync(address);
        Assert.Equal("text/calendar; charset=utf-8", r.Content.Headers.ContentType!.ToString());
        Assert.Equal("no-cache, private", r.Headers.CacheControl!.ToString());
        Assert.Equal(string.Join("\r\n",
            "BEGIN:VCALENDAR", "VERSION:2.0", "PRODID:-//Marketing Kanban//Calendar feed//EN", "METHOD:PUBLISH", "NAME:My tasks", "X-WR-CALNAME:My tasks",
            "REFRESH-INTERVAL;VALUE=DURATION:PT1H", "X-PUBLISHED-TTL:PT1H",
            "BEGIN:VEVENT", $"UID:{first}", "DTSTAMP:20270104T093000Z", "DTSTART;VALUE=DATE:20270131", "DTEND;VALUE=DATE:20270201", "SUMMARY:Flyer", "TRANSP:TRANSPARENT", "END:VEVENT",
            "BEGIN:VEVENT", $"UID:{second}", "DTSTAMP:20270104T093000Z", "DTSTART;VALUE=DATE:20270228", "DTEND;VALUE=DATE:20270301", "SUMMARY:Newsletter", "TRANSP:TRANSPARENT", "END:VEVENT",
            "END:VCALENDAR", ""), await r.Content.ReadAsStringAsync());
        var head = await Calendar().SendAsync(new HttpRequestMessage(HttpMethod.Head, address));
        Assert.Equal(HttpStatusCode.OK, head.StatusCode);
    }

    [Fact]
    public async Task It_has_the_tickets_of_my_tasks_with_a_due_date()
    {
        await SetUpAsync();
        var hidden = await BoardAsync("Not Ann's", "HID");
        var archived = await BoardAsync("Archived", "ARC", _ann);
        await TicketAsync("Mine", "2027-01-10");
        await TicketAsync("Mine in the backlog, long ago", "2020-01-10", column: "Backlog");
        await TicketAsync("No date", null);
        await TicketAsync("Done", "2027-01-10", column: "Done");
        await TicketAsync("Of Bob", "2027-01-10", _bob);
        await TicketAsync("Of an admin", "2027-01-11", _admin, hidden); // not a member, but sees every board
        await TicketAsync("Of an archived board", "2027-01-10", board: archived);
        await Ok(As(_admin).PostAsync($"/api/boards/{archived.Id}/archive", null));

        foreach (var (user, expected) in new[] { (_ann, new[] { "Mine in the backlog\\, long ago", "Mine" }), (_bob, ["Of Bob"]), (_admin, ["Of an admin"]) })
        {
            Assert.Equal(expected, await TitlesAsync(await AddressAsync(user)));
            var tasks = (await Json(await As(user).GetAsync("/api/me/tasks"))).GetProperty("tickets").EnumerateArray()
                .Where(t => t.GetProperty("dueDate").ValueKind != JsonValueKind.Null).Select(t => t.GetProperty("title").GetString()!.Replace(",", "\\,"));
            Assert.Equal(expected, tasks);
        }
    }

    [Fact]
    public async Task A_change_moves_the_same_event()
    {
        await SetUpAsync();
        var id = await TicketAsync("Flyer", "2027-01-31");
        var address = await AddressAsync(_ann);
        await Ok(As(_admin).PutAsJsonAsync($"{TicketUrl(id)}/due-date", new { from = "2027-01-31", to = "2027-03-01" }));
        await ChangeAsync(id, "Poster", "2027-03-05");

        var text = await ReadAsync(address);
        Assert.Contains($"UID:{id}\r\nDTSTAMP:20270104T093000Z\r\nDTSTART;VALUE=DATE:20270305\r\nDTEND;VALUE=DATE:20270306\r\nSUMMARY:Poster\r\n", text);
        Assert.Equal(1, text.Split("BEGIN:VEVENT").Length - 1);
    }

    [Fact]
    public async Task A_ticket_leaves_when_it_is_no_longer_yours_to_do()
    {
        await SetUpAsync();
        var done = await TicketAsync("Done", "2027-01-10");
        var archived = await TicketAsync("Archived", "2027-01-11");
        var deleted = await TicketAsync("Deleted", "2027-01-12");
        var unassigned = await TicketAsync("Unassigned", "2027-01-13");
        var undated = await TicketAsync("Undated", "2027-01-14");
        await TicketAsync("Stays", "2027-01-15");
        var address = await AddressAsync(_ann);
        Assert.Equal(6, (await TitlesAsync(address)).Length);

        await Ok(As(_admin).PostAsJsonAsync($"{TicketUrl(done)}/move", new { columnId = ColumnId("Done") }));
        await Ok(As(_admin).PostAsync($"{TicketUrl(archived)}/archive", null));
        await Ok(As(_admin).DeleteAsync(TicketUrl(deleted)));
        await Ok(As(_admin).DeleteAsync($"{TicketUrl(unassigned)}/assignees/{_ann.Id}"));
        await ChangeAsync(undated, "Undated", null);
        Assert.Equal(["Stays"], await TitlesAsync(address));
    }

    [Fact]
    public async Task A_board_you_cant_see_any_more_is_gone_from_it()
    {
        await SetUpAsync();
        await TicketAsync("Ann's", "2027-01-10");
        var elsewhere = await BoardAsync("Elsewhere", "ELS");
        await TicketAsync("The admin's", "2027-01-10", _admin, elsewhere);
        var (ann, admin) = (await AddressAsync(_ann), await AddressAsync(_admin));
        Assert.Equal((1, 1), ((await TitlesAsync(ann)).Length, (await TitlesAsync(admin)).Length));

        // Straight in the database, so the tickets stay assigned to them.
        await NewContext().BoardMembers.Where(m => m.UserId == _ann.Id).ExecuteDeleteAsync();
        await NewContext().Users.Where(u => u.Id == _admin.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.WorkspaceRole, WorkspaceRole.Member));
        Assert.Empty(await TitlesAsync(ann));
        Assert.Empty(await TitlesAsync(admin));
    }

    [Fact]
    public async Task It_is_off_until_you_switch_it_on_and_has_one_address_at_a_time()
    {
        await SetUpAsync();
        async Task<JsonElement> Since(User user) => (await Json(await As(user).GetAsync("/api/me/calendar-feed"))).GetProperty("since");
        Assert.Equal(JsonValueKind.Null, (await Since(_ann)).ValueKind);
        await GoneAsync($"/api/calendar/feed/{new string('a', 43)}.ics");

        var first = await AddressAsync(_ann);
        var bobs = await AddressAsync(_bob);
        Assert.Equal(new DateTimeOffset(2027, 1, 4, 9, 30, 0, TimeSpan.Zero), (await Since(_ann)).GetDateTimeOffset());
        var second = await AddressAsync(_ann);
        Assert.NotEqual(first, second);
        await GoneAsync(first);
        await ReadAsync(second);
        // Nothing we keep opens it.
        var secret = second.Split('/')[^1].Replace(".ics", "");
        Assert.Equal(43, secret.Length);
        Assert.DoesNotContain(await NewContext().CalendarFeeds.Select(f => f.TokenHash).ToListAsync(), h => h.Contains(secret));

        await Ok(As(_ann).DeleteAsync("/api/me/calendar-feed"));
        await Ok(As(_ann).DeleteAsync("/api/me/calendar-feed")); // already off
        Assert.Equal(JsonValueKind.Null, (await Since(_ann)).ValueKind);
        await GoneAsync(second);
        await ReadAsync(bobs); // someone else's goes on
    }

    [Fact]
    public async Task Switching_it_on_twice_at_the_same_moment_leaves_one_that_works()
    {
        await SetUpAsync();
        var addresses = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => AddressAsync(_ann)));
        var status = await Task.WhenAll(addresses.Select(async a => (await Calendar().GetAsync(a)).StatusCode));
        Assert.Equal(1, status.Count(s => s == HttpStatusCode.OK));
        Assert.Equal(1, await NewContext().CalendarFeeds.CountAsync());
    }

    [Fact]
    public async Task It_ends_with_a_new_password_and_when_the_account_is_disabled_or_erased()
    {
        await SetUpAsync();
        async Task<bool> ChangedAsync(User user) => (await Json(await As(user).PostAsJsonAsync("/api/auth/change-password",
            new { currentPassword = TestUsers.Password, newPassword = TestUsers.Password }))).GetProperty("calendarFeedEnded").GetBoolean();
        var (ann, bob) = (await AddressAsync(_ann), await AddressAsync(_bob));
        Assert.True(await ChangedAsync(_ann)); // so the page can say it
        await GoneAsync(ann);
        Assert.False(await ChangedAsync(_ann));
        await ReadAsync(bob);

        await Ok(As(_admin).PostAsync($"/api/users/{_bob.Id}/disable", null));
        await GoneAsync(bob);
        await Ok(As(_admin).PostAsync($"/api/users/{_bob.Id}/enable", null));
        await GoneAsync(bob); // not back by itself
        // Also when the row is still there, such as one made while the account was being disabled.
        ann = await AddressAsync(_ann);
        await NewContext().Users.Where(u => u.Id == _ann.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.IsDisabled, true));
        await GoneAsync(ann);
        await Ok(As(_admin).PostAsync($"/api/users/{_ann.Id}/erase", null));
        Assert.Equal(0, await NewContext().CalendarFeeds.CountAsync());
    }

    /// <summary>Someone else with a copy of the session asks for an address while the owner chooses a new password.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_address_asked_for_during_a_password_change_does_not_outlive_it(bool hadOne)
    {
        await SetUpAsync();
        var session = await SessionAsync(_ann);
        if (hadOne)
            await AddressAsync(_ann);
        // What every change of the way in does, stopped just before it is final.
        var change = NewContext();
        await using var tx = await change.Database.BeginTransactionAsync();
        await change.UserSessions.Where(s => s.UserId == _ann.Id).ExecuteDeleteAsync();
        await change.CalendarFeeds.Where(f => f.UserId == _ann.Id).ExecuteDeleteAsync();
        var asking = MakeAsync(_ann, session);
        await WaitingAsync();
        await tx.CommitAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, (await asking).StatusCode);
        Assert.Equal(0, await NewContext().CalendarFeeds.CountAsync());
        Assert.Equal(HttpStatusCode.Unauthorized, (await MakeAsync(_ann, session)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await MakeAsync(_ann, null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await MakeAsync(_ann, await SessionAsync(_bob))).StatusCode);
    }

    [Fact]
    public async Task A_password_change_waits_for_an_address_that_is_being_made_and_ends_it()
    {
        await SetUpAsync();
        var session = await SessionAsync(_ann);
        // An address that is almost made: the service holds on to the session like this.
        var making = NewContext();
        await using var tx = await making.Database.BeginTransactionAsync();
        await making.Database.ExecuteSqlAsync($"""SELECT 1 FROM "UserSessions" WHERE "Id" = {session} FOR SHARE""");
        making.CalendarFeeds.Add(new CalendarFeed { UserId = _ann.Id, TokenHash = new string('a', 64), CreatedAt = DateTimeOffset.UtcNow });
        await making.SaveChangesAsync();
        var changing = As(_ann).PostAsJsonAsync("/api/auth/change-password", new { currentPassword = TestUsers.Password, newPassword = TestUsers.Password });
        await WaitingAsync();
        await tx.CommitAsync();
        Assert.True((await Json(await changing)).GetProperty("calendarFeedEnded").GetBoolean());
        Assert.Equal(0, await NewContext().CalendarFeeds.CountAsync());
    }

    /// <summary>Until a request waits for a lock in this database, or a moment when it never does.</summary>
    private async Task WaitingAsync()
    {
        for (var i = 0; i < 100; i++)
        {
            var waiting = await NewContext().Database.SqlQuery<int>(
                $"""SELECT count(*)::int AS "Value" FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock'""").SingleAsync();
            if (waiting > 0)
                return;
            await Task.Delay(50);
        }
    }

    [Fact]
    public async Task The_address_is_never_in_the_logs()
    {
        await SetUpAsync();
        var old = await AddressAsync(_ann);
        var address = await AddressAsync(_ann);
        var before = Console.Out;
        var log = new StringWriter();
        try
        {
            Console.SetOut(TextWriter.Synchronized(log));
            await ReadAsync(address);
            await GoneAsync(old);
            await Calendar().PostAsync(address, null); // refused, and logged by another part
            await Calendar().GetAsync(address.Replace("/api/calendar/feed", "/API/Calendar/Feed"));
            await Calendar().GetAsync(address + "/more?x=1");
        }
        finally
        {
            Console.SetOut(before);
        }
        var text = log.ToString();
        foreach (var secret in new[] { old, address }.Select(a => a.Split('/')[^1].Replace(".ics", "")))
            Assert.DoesNotContain(secret, text);
        Assert.Contains("GET /api/calendar/feed/*** responded 200", text);
        Assert.Contains("CALENDAR_FEED_NOT_FOUND for GET /api/calendar/feed/***", text);
        Assert.Contains("Refused POST /api/calendar/feed/***", text);
    }

    [Fact]
    public async Task Reading_is_limited_per_address_it_comes_from()
    {
        await SetUpAsync();
        var address = await AddressAsync(_ann);
        var client = Calendar();
        for (var i = 0; i < LoginRateLimit.CalendarReadsPerMinute; i++)
            Assert.NotEqual(HttpStatusCode.TooManyRequests, (await client.GetAsync(address.Replace(".ics", "x.ics"))).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await client.GetAsync(address)).StatusCode);
    }
}

public class CalendarTextTests
{
    private static string[] Lines(string title, DateOnly? date = null) =>
        CalendarText.Of("My tasks", [new CalendarDay(Guid.Empty, title, date ?? new DateOnly(2027, 1, 31))], DateTimeOffset.UnixEpoch).Split("\r\n");

    [Theory]
    [InlineData("A, b; c\\d: \"e\"", "SUMMARY:A\\, b\\; c\\\\d: \"e\"")]
    [InlineData("A\r\nEND:VEVENT\nBEGIN:VEVENT\u2028x\u0000", "SUMMARY:A  END:VEVENT BEGIN:VEVENT x ")]
    public void A_title_stays_one_line_of_text(string title, string expected)
    {
        var lines = Lines(title);
        Assert.Contains(expected, lines);
        Assert.Single(lines, l => l == "BEGIN:VEVENT");
    }

    [Fact]
    public void A_long_title_is_folded_without_breaking_a_character()
    {
        var title = string.Concat(Enumerable.Repeat("Lancering 🚀 café ", 12)).TrimEnd();
        var lines = Lines(title);
        Assert.All(lines, l => Assert.InRange(Encoding.UTF8.GetByteCount(l), 0, 75));
        Assert.All(lines, l => Assert.DoesNotContain('\uFFFD', Encoding.UTF8.GetString(Encoding.UTF8.GetBytes(l))));
        Assert.Contains("SUMMARY:" + title + "\r\n", string.Join("\r\n", lines).Replace("\r\n ", ""));
    }

    [Fact]
    public void Without_tickets_it_is_still_a_valid_calendar()
    {
        var lines = CalendarText.Of("My tasks", [], DateTimeOffset.UnixEpoch).Split("\r\n");
        Assert.Single(lines, l => l == "BEGIN:VTIMEZONE"); // at least one part has to be in it (RFC 5545, 3.6)
        Assert.DoesNotContain("BEGIN:VEVENT", lines);
        Assert.DoesNotContain("BEGIN:VTIMEZONE", Lines("x"));
    }

    [Fact]
    public void The_last_day_there_is_has_no_day_after()
    {
        var lines = Lines("x", DateOnly.MaxValue);
        Assert.Contains("DTSTART;VALUE=DATE:99991231", lines);
        Assert.DoesNotContain(lines, l => l.StartsWith("DTEND", StringComparison.Ordinal));
    }
}
