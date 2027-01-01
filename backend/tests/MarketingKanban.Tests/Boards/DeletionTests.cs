using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using MarketingKanban.Application.Abstractions;
using MarketingKanban.Application.Attachments;
using MarketingKanban.Application.Boards;
using MarketingKanban.Application.Deletions;
using MarketingKanban.Application.Notifications;
using MarketingKanban.Application.Realtime;
using MarketingKanban.Application.Recurring;
using MarketingKanban.Domain;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;
using MarketingKanban.Infrastructure.Persistence;
using MarketingKanban.Tests.Infrastructure;
using MarketingKanban.Tests.Recurring;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace MarketingKanban.Tests.Boards;

/// <summary>Deleted things can be put back for 30 days (#231): what a delete hides, what a restore brings back, and what the cleanup removes.</summary>
[Collection(DatabaseCollection.Name)]
public class DeletionTests(PostgresFixture fixture) : DatabaseTestBase(fixture)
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

    private static async Task<JsonElement> Json(HttpResponseMessage r) =>
        JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement;
    private static async Task<string?> Code(HttpResponseMessage r) => (await Json(r)).GetProperty("code").GetString();

    /// <summary>Fails with the server's answer, not with a missing property later on.</summary>
    private static async Task<JsonElement> Ok(Task<HttpResponseMessage> request)
    {
        var r = await request;
        Assert.True(r.IsSuccessStatusCode, $"{r.RequestMessage!.Method} {r.RequestMessage.RequestUri}: {r.StatusCode} {await r.Content.ReadAsStringAsync()}");
        return r.StatusCode == HttpStatusCode.NoContent ? default : await Json(r);
    }

    private User _admin = null!, _member = null!, _outsider = null!, _owner = null!;
    private Board _board = null!, _other = null!;
    private string Url => $"/api/boards/{_board.Id}";
    private Guid ColumnId(string name) => _board.Columns.Single(c => c.Name == name).Id;

    private async Task SetUpAsync()
    {
        _admin = await TestUsers.AddAsync(NewContext(), "boardadmin@example.test");
        _member = await TestUsers.AddAsync(NewContext(), "member@example.test");
        _outsider = await TestUsers.AddAsync(NewContext(), "outsider@example.test");
        _owner = await TestUsers.AddAsync(NewContext(), "owner@example.test", WorkspaceRole.Admin);
        _board = await AddBoardAsync("SOC", _member);
        _other = await AddBoardAsync("HR", _outsider);
    }

    private async Task<Board> AddBoardAsync(string prefix, User member)
    {
        var board = new Board { Id = Guid.NewGuid(), Name = prefix, Prefix = prefix, CreatedAt = _time.GetUtcNow() };
        foreach (var (name, category, position) in Column.Defaults)
            board.Columns.Add(new Column { Id = Guid.NewGuid(), Name = name, Category = category, Position = position });
        board.Members.Add(new BoardMember { UserId = _admin.Id, Role = BoardRole.Admin, AddedAt = _time.GetUtcNow() });
        board.Members.Add(new BoardMember { UserId = member.Id, Role = BoardRole.Member, AddedAt = _time.GetUtcNow() });
        var db = NewContext();
        db.Boards.Add(board);
        await db.SaveChangesAsync();
        return board;
    }

    private async Task<Guid> AddTicket(string title, string column = "To Do", DateOnly? due = null) =>
        (await Ok(As(_admin).PostAsJsonAsync($"{Url}/tickets", new { columnId = ColumnId(column), title, dueDate = due }))).GetProperty("id").GetGuid();
    private async Task<Guid> AddLabel(string name) =>
        (await Ok(As(_admin).PostAsJsonAsync($"{Url}/labels", new { name, color = "Blue" }))).GetProperty("id").GetGuid();
    private async Task<Guid> AddComment(Guid ticket, string body, User? by = null) =>
        (await Ok(As(by ?? _member).PostAsJsonAsync($"{Url}/tickets/{ticket}/comments", new { body }))).GetProperty("id").GetGuid();
    private async Task<Guid> AddField(string name)
    {
        var board = await Ok(As(_admin).PostAsJsonAsync($"{Url}/fields", new { name, type = "Text" }));
        return Guid.Parse(board.GetProperty("fields").EnumerateArray().Single(f => f.GetProperty("name").GetString() == name).GetProperty("key").GetString()!);
    }
    private async Task<Guid> AddTemplate(string name) =>
        (await Ok(As(_admin).PostAsJsonAsync($"{Url}/description-templates", new { name, body = "<p>Goal</p>" }))).GetProperty("id").GetGuid();
    private async Task<Guid> AddRecurring(string title, string column = "To Do", params Guid[] labels) =>
        (await Ok(As(_admin).PostAsJsonAsync($"{Url}/recurring", new
        {
            title, columnId = ColumnId(column), frequency = "Daily", interval = 1, startDate = "2026-12-14",
            assigneeIds = new[] { _member.Id }, labelIds = labels,
        }))).GetProperty("id").GetGuid();

    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3];
    private async Task<Guid> Upload(Guid ticket, string name, bool inline = false) =>
        (await Ok(SendFile(ticket, name, inline))).GetProperty("id").GetGuid();
    private Task<HttpResponseMessage> SendFile(Guid ticket, string name, bool inline = false)
    {
        var file = new ByteArrayContent(Png);
        file.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        var form = new MultipartFormDataContent { { file, "file", name } };
        if (inline)
            form.Add(new StringContent("true"), "inline");
        return As(_member).PostAsync($"{Url}/tickets/{ticket}/attachments", form);
    }
    private string FileOf(Guid id) => Path.Combine(Api.AttachmentsPath, id.ToString("N"));
    private async Task<HttpStatusCode> Download(Guid id) => (await As(_member).GetAsync($"{Url}/attachments/{id}")).StatusCode;

    private async Task SetDescription(Guid ticket, string html)
    {
        var t = await Ok(As(_member).GetAsync($"{Url}/tickets/{ticket}"));
        await Ok(As(_member).PutAsJsonAsync($"{Url}/tickets/{ticket}", new
        {
            title = t.GetProperty("title").GetString(), description = html, dueDate = t.GetProperty("dueDate").GetString(), version = t.GetProperty("version").GetUInt32(),
        }));
    }
    private string Image(Guid id) => $"<p>See</p><img src=\"{Attachment.UrlOf(_board.Id, id)}\">";

    private Task Delete(string path, User? by = null) => Ok(As(by ?? _admin).DeleteAsync($"{Url}/{path}"));
    private async Task<List<JsonElement>> Deletions(User? by = null) =>
        [.. (await Ok(As(by ?? _admin).GetAsync($"{Url}/deletions"))).EnumerateArray()];
    private async Task<Guid> Only(string kind) =>
        Assert.Single(await Deletions(), d => d.GetProperty("kind").GetString() == kind).GetProperty("id").GetGuid();
    private Task<HttpResponseMessage> Restore(Guid deletion, string? name = null, User? by = null) =>
        As(by ?? _admin).PostAsJsonAsync($"{Url}/deletions/{deletion}/restore", new { name });
    private async Task<JsonElement> Restored(string kind, string? name = null) => await Ok(Restore(await Only(kind), name));

    private async Task<T> Run<TService, T>(Func<TService, Task<T>> run) where TService : notnull
    {
        using var scope = Api.Services.CreateScope();
        return await run(scope.ServiceProvider.GetRequiredService<TService>());
    }
    private Task<int> Cleanup() => Run((DeletionService s) => s.CleanupAsync(CancellationToken.None));
    private Task<SweepResult> Sweep() => Run((AttachmentSweeper s) => s.SweepAsync(CancellationToken.None));

    private List<TicketActivityType> Activity(Guid ticket) =>
        [.. NewContext().TicketActivity.Where(a => a.TicketId == ticket).OrderBy(a => a.CreatedAt).ThenBy(a => a.Step).Select(a => a.Type)];

    // ---- the rule itself

    [Fact]
    public void Everything_that_can_be_deleted_is_left_out_of_every_query()
    {
        var model = NewContext().Model;
        var deletable = model.GetEntityTypes().Where(e => typeof(IDeletable).IsAssignableFrom(e.ClrType)).ToList();

        Assert.Equal(Enum.GetValues<DeletedKind>().Length, deletable.Count);
        Assert.All(deletable, e => Assert.NotNull(e.FindDeclaredQueryFilter(DeletedItems.Filter)));
    }

    [Fact]
    public async Task Only_board_and_workspace_admins_see_restore_and_remove_whoever_deleted_it()
    {
        await SetUpAsync();
        await Delete($"tickets/{await AddTicket("Launch")}", _member);
        var id = await Only("Ticket");

        foreach (var (user, status) in new[] { (_member, HttpStatusCode.Forbidden), (_outsider, HttpStatusCode.NotFound) })
        {
            Assert.Equal(status, (await As(user).GetAsync($"{Url}/deletions")).StatusCode);
            Assert.Equal(status, (await Restore(id, by: user)).StatusCode);
            Assert.Equal(status, (await As(user).DeleteAsync($"{Url}/deletions/{id}")).StatusCode);
        }
        // Through another board the same admin manages: not found, and nothing happens.
        Assert.Equal("DELETION_NOT_FOUND", await Code(await As(_admin).PostAsJsonAsync($"/api/boards/{_other.Id}/deletions/{id}/restore", new { })));
        Assert.Equal("DELETION_NOT_FOUND", await Code(await As(_admin).DeleteAsync($"/api/boards/{_other.Id}/deletions/{id}")));
        Assert.Empty((await Ok(As(_admin).GetAsync($"/api/boards/{_other.Id}/deletions"))).EnumerateArray());

        var row = Assert.Single(await Deletions(_owner));
        Assert.Equal(("Launch", "SOC-001"), (row.GetProperty("name").GetString(), row.GetProperty("ticketKey").GetString()));
        Assert.Equal(_member.Id, row.GetProperty("deletedBy").GetProperty("id").GetGuid());
        Assert.Equal(_time.GetUtcNow().AddDays(30), row.GetProperty("goneAt").GetDateTimeOffset());
        await Ok(Restore(id, by: _owner));
    }

    [Fact]
    public async Task On_an_archived_board_nothing_is_restored_or_removed()
    {
        await SetUpAsync();
        await Delete($"tickets/{await AddTicket("Launch")}");
        var id = await Only("Ticket");
        await Ok(As(_owner).PostAsync($"{Url}/archive", null));

        Assert.False((await Restore(id, by: _owner)).IsSuccessStatusCode);
        Assert.False((await As(_owner).DeleteAsync($"{Url}/deletions/{id}")).IsSuccessStatusCode);

        await Ok(As(_owner).PostAsync($"{Url}/restore", null));
        await Ok(Restore(id));
    }

    // ---- tickets

    [Fact]
    public async Task A_deleted_ticket_shows_nowhere_and_nothing_can_be_done_with_it()
    {
        await SetUpAsync();
        var ticket = await AddTicket("Zebra launch", due: new DateOnly(2026, 12, 14));
        var kept = await AddTicket("Kept", due: new DateOnly(2026, 12, 14));
        var (label, field) = (await AddLabel("Video"), await AddField("Budget"));
        foreach (var id in new[] { ticket, kept })
        {
            await Ok(As(_admin).PostAsJsonAsync($"{Url}/tickets/{id}/assignees", new { userId = _member.Id }));
            await Ok(As(_admin).PostAsJsonAsync($"{Url}/tickets/{id}/labels", new { labelId = label }));
            await Ok(As(_admin).PutAsJsonAsync($"{Url}/tickets/{id}/fields/{field}", new { value = "100" }));
        }
        var comment = await AddComment(ticket, "<p>Zebra text</p>");
        var file = await Upload(ticket, "brief.png");
        var version = (await Ok(As(_member).GetAsync($"{Url}/tickets/{ticket}"))).GetProperty("version").GetUInt32();

        await Delete($"tickets/{ticket}");

        // Every page that lists or finds tickets.
        async Task<string> Read(string url, User? by = null) => await (await As(by ?? _member).GetAsync(url)).Content.ReadAsStringAsync();
        foreach (var url in new[] { $"{Url}/tickets", $"{Url}/tickets?archived=true", "/api/me/tasks", "/api/calendar?from=2026-12-01&to=2026-12-31", "/api/me/inbox", "/api/boards/overview", "/api/boards", "/api/search?q=Zebra", $"{Url}/tickets/search?q=Zebra" })
        {
            var text = await Read(url);
            Assert.DoesNotContain("Zebra", text);
            Assert.DoesNotContain(ticket.ToString(), text);
        }
        Assert.Contains(kept.ToString(), await Read($"{Url}/tickets"));
        Assert.Contains(kept.ToString(), await Read("/api/me/tasks"));
        Assert.Contains(kept.ToString(), await Read("/api/calendar?from=2026-12-01&to=2026-12-31"));
        Assert.Equal(1, (await Ok(As(_admin).GetAsync($"{Url}/fields/{field}/usage"))).GetProperty("tickets").GetInt32());

        // Every address of the ticket itself, its comments and its files.
        var update = new { title = "New", description = "", version };
        (HttpMethod Method, string Path, object? Body)[] calls =
        [
            (HttpMethod.Get, $"tickets/{ticket}", null), (HttpMethod.Get, "tickets/number/1", null),
            (HttpMethod.Get, $"tickets/{ticket}/activity", null), (HttpMethod.Get, $"tickets/{ticket}/comments", null),
            (HttpMethod.Get, $"tickets/{ticket}/attachments", null), (HttpMethod.Get, $"attachments/{file}", null),
            (HttpMethod.Put, $"tickets/{ticket}", update),
            (HttpMethod.Put, $"tickets/{ticket}/due-date", new { from = "2026-12-14", to = "2026-12-15" }),
            (HttpMethod.Post, $"tickets/{ticket}/move", new { columnId = ColumnId("Review") }), (HttpMethod.Post, $"tickets/{ticket}/move-to-board", null),
            (HttpMethod.Post, $"tickets/{ticket}/duplicate", null),
            (HttpMethod.Post, $"tickets/{ticket}/archive", null), (HttpMethod.Post, $"tickets/{ticket}/restore", null), (HttpMethod.Delete, $"tickets/{ticket}", null),
            (HttpMethod.Post, $"tickets/{ticket}/labels", new { labelId = label }), (HttpMethod.Delete, $"tickets/{ticket}/labels/{label}", null),
            (HttpMethod.Post, $"tickets/{ticket}/assignees", new { userId = _admin.Id }), (HttpMethod.Delete, $"tickets/{ticket}/assignees/{_member.Id}", null),
            (HttpMethod.Post, $"tickets/{ticket}/watchers", new { userId = _member.Id }), (HttpMethod.Delete, $"tickets/{ticket}/watchers/{_member.Id}", null),
            (HttpMethod.Put, $"tickets/{ticket}/reporter", new { userId = _member.Id }), (HttpMethod.Put, $"tickets/{ticket}/fields/{field}", new { value = "5" }),
            (HttpMethod.Post, $"tickets/{ticket}/comments", new { body = "<p>Hi</p>" }),
            (HttpMethod.Put, $"comments/{comment}", new { body = "<p>Hi</p>" }), (HttpMethod.Delete, $"comments/{comment}", null), (HttpMethod.Delete, $"attachments/{file}", null),
        ];
        var before = NewContext().TicketActivity.Count(a => a.TicketId == ticket);
        foreach (var (method, path, body) in calls)
        {
            var r = await As(_member).SendAsync(new HttpRequestMessage(method, $"{Url}/{path}") { Content = body is null ? null : JsonContent.Create(body) });
            Assert.True(r.StatusCode == HttpStatusCode.NotFound, $"{method} {path}: {r.StatusCode} {await r.Content.ReadAsStringAsync()}");
        }
        Assert.Equal("TICKET_DELETED", await Code(await As(_member).GetAsync($"{Url}/tickets/number/1")));
        Assert.Equal("TICKET_NOT_FOUND", await Code(await As(_member).GetAsync($"{Url}/tickets/number/99")));

        // The jobs that run by themselves.
        await Run((ReminderProcessor p) => p.ProcessAsync(CancellationToken.None));
        Assert.DoesNotContain(NewContext().SentReminders, r => r.TicketId == ticket);
        Assert.Contains(NewContext().SentReminders, r => r.TicketId == kept);
        Assert.Equal(before, NewContext().TicketActivity.Count(a => a.TicketId == ticket));
    }

    [Fact]
    public async Task A_restored_ticket_is_back_with_everything_on_it_at_the_bottom_of_its_column()
    {
        await SetUpAsync();
        var ticket = await AddTicket("Launch");
        var (label, field) = (await AddLabel("Video"), await AddField("Budget"));
        await Ok(As(_admin).PostAsJsonAsync($"{Url}/tickets/{ticket}/assignees", new { userId = _member.Id }));
        await Ok(As(_admin).PostAsJsonAsync($"{Url}/tickets/{ticket}/labels", new { labelId = label }));
        await Ok(As(_admin).PutAsJsonAsync($"{Url}/tickets/{ticket}/fields/{field}", new { value = "100" }));
        var image = await Upload(ticket, "pasted.png", inline: true);
        await SetDescription(ticket, Image(image));
        var comment = await AddComment(ticket, "<p>Looks good</p>");
        var file = await Upload(ticket, "brief.png");
        var before = await Ok(As(_member).GetAsync($"{Url}/tickets/{ticket}"));
        await AddTicket("Second");

        await Delete($"tickets/{ticket}", _member);
        Assert.Equal(HttpStatusCode.NotFound, await Download(image));
        var third = await AddTicket("Third"); // the number isn't given out again
        var restored = await Restored("Ticket");

        Assert.Equal(("SOC-001", "To Do"), (restored.GetProperty("ticketKey").GetString(), restored.GetProperty("column").GetString()));
        var after = await Ok(As(_member).GetAsync($"{Url}/tickets/{ticket}"));
        foreach (var name in new[] { "number", "title", "description", "columnId", "assignees", "labels", "watchers", "reporter", "fields", "badges", "createdAt", "createdBy" })
            Assert.Equal(before.GetProperty(name).GetRawText(), after.GetProperty(name).GetRawText());
        Assert.Equal(comment, Assert.Single((await Ok(As(_member).GetAsync($"{Url}/tickets/{ticket}/comments"))).EnumerateArray()).GetProperty("id").GetGuid());
        Assert.Equal(HttpStatusCode.OK, await Download(file));
        Assert.Equal(HttpStatusCode.OK, await Download(image));
        Assert.Equal(["Second", "Third", "Launch"], (await Ok(As(_member).GetAsync($"{Url}/tickets"))).EnumerateArray().Select(t => t.GetProperty("title").GetString()!));
        Assert.Equal(3, NewContext().Tickets.Single(t => t.Id == third).Number);
        Assert.Equal([TicketActivityType.Deleted, TicketActivityType.RestoredFromDeleted], Activity(ticket).TakeLast(2));
        Assert.Empty(await Deletions());

        // Like any other ticket again: deleted a second time, and back a second time.
        await Delete($"tickets/{ticket}");
        await Restored("Ticket");
        Assert.Equal(HttpStatusCode.OK, (await As(_member).GetAsync($"{Url}/tickets/{ticket}")).StatusCode);
    }

    [Fact]
    public async Task A_ticket_deleted_from_the_archive_goes_back_there()
    {
        await SetUpAsync();
        var ticket = await AddTicket("Old");
        await Ok(As(_admin).PostAsync($"{Url}/tickets/{ticket}/archive", null));
        await Delete($"tickets/{ticket}");
        Assert.Empty((await Ok(As(_admin).GetAsync($"{Url}/tickets?archived=true"))).EnumerateArray());

        var restored = await Restored("Ticket");

        Assert.Equal(JsonValueKind.Null, restored.GetProperty("column").ValueKind);
        Assert.Null(NewContext().TicketActivity.Single(a => a.Type == TicketActivityType.RestoredFromDeleted).NewValue);
        Assert.Single((await Ok(As(_admin).GetAsync($"{Url}/tickets?archived=true"))).EnumerateArray());
        Assert.Empty((await Ok(As(_admin).GetAsync($"{Url}/tickets"))).EnumerateArray());
    }

    [Fact]
    public async Task Deleted_things_dont_keep_a_column_and_go_to_the_backlog_when_it_is_gone()
    {
        await SetUpAsync();
        var ticket = await AddTicket("Launch", "Review");
        var recurring = await AddRecurring("Weekly", "Review");
        await Delete($"tickets/{ticket}");
        await Delete($"recurring/{recurring}");

        await Delete($"columns/{ColumnId("Review")}");

        Assert.Equal("Backlog", (await Restored("Ticket")).GetProperty("column").GetString());
        Assert.Equal("Backlog", (await Restored("RecurringTicket")).GetProperty("column").GetString());
        Assert.Equal(ColumnId("Backlog"), NewContext().Tickets.Single(t => t.Id == ticket).ColumnId);
        // The history says where it is now: its last move was to a column that is gone.
        Assert.Equal("Backlog", NewContext().TicketActivity.Single(a => a.Type == TicketActivityType.RestoredFromDeleted).NewValue);
        Assert.Equal(ColumnId("Backlog"), NewContext().RecurringTasks.Single().ColumnId);
    }

    [Fact]
    public async Task Whether_it_is_done_follows_from_what_its_column_is_now_and_auto_archive_starts_counting_again()
    {
        await SetUpAsync();
        var (done, review) = (await AddTicket("Done", "Done"), await AddTicket("Review", "Review"));
        await Ok(As(_admin).PutAsJsonAsync($"{Url}/auto-archive", new { days = 7 }));
        await Delete($"tickets/{done}");
        await Delete($"tickets/{review}");
        // Meanwhile Review becomes a Done column.
        await Ok(As(_admin).PutAsJsonAsync($"{Url}/columns/{ColumnId("Review")}", new { name = "Review", category = "Done" }));
        _time.Advance(TimeSpan.FromDays(20));
        foreach (var d in await Deletions())
            await Ok(Restore(d.GetProperty("id").GetGuid()));

        Assert.Equal(new DateTimeOffset(2026, 12, 14, 9, 0, 0, TimeSpan.Zero), NewContext().Tickets.Single(t => t.Id == done).CompletedAt);
        Assert.Equal(_time.GetUtcNow(), NewContext().Tickets.Single(t => t.Id == review).CompletedAt);
        Assert.Equal(0, await Run((AutoArchiveService s) => s.RunAsync(CancellationToken.None)));

        await Delete($"tickets/{done}");
        await Ok(As(_admin).PutAsJsonAsync($"{Url}/columns/{ColumnId("Done")}", new { name = "Done", category = "Started" }));
        await Restored("Ticket");
        Assert.Null(NewContext().Tickets.Single(t => t.Id == done).CompletedAt);
    }

    [Fact]
    public async Task Its_notifications_go_with_a_deleted_ticket_and_a_restore_tells_nobody()
    {
        await SetUpAsync();
        var (ticket, kept) = (await AddTicket("Launch"), await AddTicket("Kept"));
        foreach (var id in new[] { ticket, kept })
            await Ok(As(_admin).PostAsJsonAsync($"{Url}/tickets/{id}/assignees", new { userId = _member.Id }));
        Assert.Equal(2, NewContext().InboxItems.Count(i => i.RecipientId == _member.Id));

        await Delete($"tickets/{ticket}");
        Assert.Equal([kept], NewContext().InboxItems.IgnoreQueryFilters().Select(i => i.TicketId).Distinct().ToList());
        Assert.Equal([kept], NewContext().PendingNotifications.IgnoreQueryFilters().Select(i => i.TicketId).Distinct().ToList());

        await Restored("Ticket");
        Assert.DoesNotContain(NewContext().InboxItems, i => i.TicketId == ticket);
        Assert.DoesNotContain(NewContext().PendingNotifications, i => i.TicketId == ticket);
    }

    [Fact]
    public async Task A_notification_saved_at_the_moment_of_the_delete_is_dropped_not_mailed_and_blocks_nobody()
    {
        await SetUpAsync();
        var (ticket, kept) = (await AddTicket("Launch"), await AddTicket("Kept"));
        await Delete($"tickets/{ticket}");
        var db = NewContext();
        db.PendingNotifications.Add(new PendingNotification
        {
            Id = Guid.NewGuid(), RecipientId = _member.Id, ActorId = _admin.Id, TicketId = ticket, Event = NotificationEvent.Assigned, Text = "assigned you", CreatedAt = _time.GetUtcNow(),
        });
        await db.SaveChangesAsync();
        await Ok(As(_admin).PostAsJsonAsync($"{Url}/tickets/{kept}/assignees", new { userId = _member.Id }));
        _time.Advance(TimeSpan.FromHours(1));

        Assert.Equal(1, await Run((NotificationDigestProcessor p) => p.ProcessDueAsync(CancellationToken.None)));

        Assert.Empty(NewContext().PendingNotifications.IgnoreQueryFilters());
        Assert.Contains("Kept", Assert.Single(NewContext().EmailMessages).TextBody);
    }

    [Fact]
    public async Task Someone_who_left_the_board_meanwhile_isnt_back_on_what_is_restored()
    {
        await SetUpAsync();
        var ticket = await AddTicket("Launch");
        await Ok(As(_admin).PostAsJsonAsync($"{Url}/tickets/{ticket}/assignees", new { userId = _member.Id }));
        var recurring = await AddRecurring("Daily");
        await Delete($"tickets/{ticket}");
        await Delete($"recurring/{recurring}");

        await Ok(As(_admin).DeleteAsync($"{Url}/members/{_member.Id}"));
        await Restored("Ticket");
        await Restored("RecurringTicket");

        var t = await Ok(As(_admin).GetAsync($"{Url}/tickets/{ticket}"));
        Assert.Empty(t.GetProperty("assignees").EnumerateArray());
        Assert.DoesNotContain(t.GetProperty("watchers").EnumerateArray(), w => w.GetProperty("id").GetGuid() == _member.Id);
        Assert.Empty(Assert.Single((await Ok(As(_admin).GetAsync($"{Url}/recurring"))).EnumerateArray()).GetProperty("assignees").EnumerateArray());
    }

    // ---- comments and files

    [Fact]
    public async Task A_deleted_comment_comes_back_in_its_place_without_notifying_anyone()
    {
        await SetUpAsync();
        var ticket = await AddTicket("Launch");
        var first = await AddComment(ticket, "<p>First <strong>one</strong></p>");
        _time.Advance(TimeSpan.FromMinutes(1));
        await AddComment(ticket, "<p>Second</p>");
        await Delete($"comments/{first}", _member);
        Assert.Equal(1, (await Ok(As(_admin).GetAsync($"{Url}/tickets/{ticket}"))).GetProperty("badges").GetProperty("comments").GetInt32());
        var bell = NewContext().InboxItems.Count();

        var row = Assert.Single(await Deletions());
        Assert.Equal("First one", row.GetProperty("name").GetString());
        Assert.Equal(_member.Id, row.GetProperty("author").GetProperty("id").GetGuid());
        await Restored("Comment");

        var comments = (await Ok(As(_admin).GetAsync($"{Url}/tickets/{ticket}/comments"))).EnumerateArray().ToList();
        Assert.Equal(["<p>Second</p>", "<p>First <strong>one</strong></p>"], comments.Select(c => c.GetProperty("body").GetString()!));
        Assert.Equal(bell, NewContext().InboxItems.Count());
        Assert.Equal(TicketActivityType.CommentRestored, Activity(ticket)[^1]);
        Assert.Equal(_member.DisplayName, NewContext().TicketActivity.Single(a => a.Type == TicketActivityType.CommentRestored).NewValue);
    }

    [Fact]
    public async Task A_deleted_file_comes_back_with_its_bytes_also_after_the_daily_sweep()
    {
        await SetUpAsync();
        var ticket = await AddTicket("Launch");
        var file = await Upload(ticket, "brief.png");
        await Delete($"attachments/{file}", _member);
        Assert.Equal(HttpStatusCode.NotFound, await Download(file));
        Assert.Empty((await Ok(As(_admin).GetAsync($"{Url}/tickets/{ticket}/attachments"))).EnumerateArray());

        _time.Advance(DateTimeOffset.UtcNow - _time.GetUtcNow() + TimeSpan.FromDays(2)); // the file's own time is the real clock's
        await Sweep();
        Assert.True(File.Exists(FileOf(file)));
        await Restored("Attachment");

        Assert.Equal(Png, await As(_member).GetByteArrayAsync($"{Url}/attachments/{file}"));
        Assert.Equal(TicketActivityType.AttachmentRestored, Activity(ticket)[^1]);
    }

    [Fact]
    public async Task The_sweep_leaves_everything_of_a_deleted_ticket_alone()
    {
        await SetUpAsync();
        var ticket = await AddTicket("Launch");
        var image = await Upload(ticket, "pasted.png", inline: true);
        await SetDescription(ticket, Image(image));
        var file = await Upload(ticket, "brief.png");
        // Shown by a second ticket too: it has no ticket of its own once the first is deleted, and only deleted ones show it.
        var copy = await AddTicket("Copy");
        await SetDescription(copy, Image(image));
        await Delete($"tickets/{ticket}");
        Assert.Equal(HttpStatusCode.OK, await Download(image));
        await Delete($"tickets/{copy}");

        _time.Advance(DateTimeOffset.UtcNow - _time.GetUtcNow() + TimeSpan.FromDays(2));
        Assert.Equal(new SweepResult(0, 0), await Sweep());

        Assert.True(File.Exists(FileOf(image)));
        Assert.True(File.Exists(FileOf(file)));
    }

    [Fact]
    public async Task What_was_on_a_deleted_ticket_waits_for_that_ticket()
    {
        await SetUpAsync();
        var ticket = await AddTicket("Launch");
        var (comment, file) = (await AddComment(ticket, "<p>Hi</p>"), await Upload(ticket, "brief.png"));
        await Delete($"comments/{comment}");
        await Delete($"attachments/{file}");
        await Delete($"tickets/{ticket}");

        foreach (var kind in new[] { "Comment", "Attachment" })
        {
            var row = Assert.Single(await Deletions(), d => d.GetProperty("kind").GetString() == kind);
            Assert.True(row.GetProperty("ticketDeleted").GetBoolean());
            Assert.Equal("SOC-001", row.GetProperty("ticketKey").GetString());
            var r = await Restore(row.GetProperty("id").GetGuid());
            Assert.Equal((HttpStatusCode.Conflict, "TICKET_DELETED"), (r.StatusCode, await Code(r)));
        }
        await Restored("Ticket");
        // Deleted before the ticket was: not back with it, but by themselves.
        Assert.Empty((await Ok(As(_admin).GetAsync($"{Url}/tickets/{ticket}/comments"))).EnumerateArray());
        Assert.False((await Deletions())[0].GetProperty("ticketDeleted").GetBoolean());
        await Restored("Comment");
        await Restored("Attachment");
        Assert.Equal(HttpStatusCode.OK, await Download(file));
    }

    // ---- labels, fields, templates, recurring tickets

    [Fact]
    public async Task A_restored_label_is_back_on_its_tickets_and_recurring_tickets()
    {
        await SetUpAsync();
        var (label, stays) = (await AddLabel("Video"), await AddLabel("Print"));
        var ticket = await AddTicket("Launch");
        foreach (var id in new[] { label, stays })
            await Ok(As(_admin).PostAsJsonAsync($"{Url}/tickets/{ticket}/labels", new { labelId = id }));
        var recurring = await AddRecurring("Daily", "To Do", label, stays);

        await Delete($"labels/{label}");

        List<string> Names(JsonElement t) => [.. t.GetProperty("labels").EnumerateArray().Select(l => l.GetProperty("name").GetString()!)];
        Assert.Equal(["Print"], Names(await Ok(As(_member).GetAsync($"{Url}/tickets/{ticket}"))));
        Assert.Equal(["Print"], Names((await Ok(As(_member).GetAsync($"{Url}/tickets")))[0]));
        Assert.Equal([stays], (await Ok(As(_member).GetAsync($"{Url}/recurring")))[0].GetProperty("labelIds").EnumerateArray().Select(l => l.GetGuid()));
        Assert.Equal(HttpStatusCode.NotFound, (await As(_member).PostAsJsonAsync($"{Url}/tickets/{ticket}/labels", new { labelId = label })).StatusCode);
        // Tickets made meanwhile don't have it.
        Assert.Equal(1, await Run((RecurringTicketGenerator g) => g.ProcessDueAsync(CancellationToken.None)));
        var made = NewContext().Tickets.Single(t => t.Title == "Daily").Id;
        Assert.Equal([stays], NewContext().TicketLabels.IgnoreQueryFilters().Where(l => l.TicketId == made).Select(l => l.LabelId).ToList());

        await Restored("Label");

        Assert.Equal(["Print", "Video"], Names(await Ok(As(_member).GetAsync($"{Url}/tickets/{ticket}"))));
        Assert.Equal(2, (await Ok(As(_member).GetAsync($"{Url}/recurring")))[0].GetProperty("labelIds").GetArrayLength());
        Assert.Equal([TicketActivityType.LabelRemoved, TicketActivityType.LabelAdded], Activity(ticket).TakeLast(2));
        Assert.Equal(recurring, NewContext().RecurringTasks.Single().Id);
    }

    [Theory]
    [InlineData("labels", "Label", "LABEL_NAME_TAKEN")]
    [InlineData("fields", "Field", "FIELD_NAME_TAKEN")]
    [InlineData("description-templates", "Template", "TEMPLATE_NAME_TAKEN")]
    public async Task A_name_in_use_by_now_asks_for_another_one(string path, string kind, string code)
    {
        await SetUpAsync();
        Task<Guid> Add(string name) => kind switch { "Label" => AddLabel(name), "Field" => AddField(name), _ => AddTemplate(name) };
        var id = await Add("Video");
        await Delete($"{path}/{id}");
        await Add("video"); // the name is free again
        var deletion = await Only(kind);

        var taken = await Restore(deletion);
        Assert.Equal((HttpStatusCode.Conflict, code), (taken.StatusCode, await Code(taken)));
        Assert.Equal(code, await Code(await Restore(deletion, " VIDEO ")));
        Assert.Equal(HttpStatusCode.BadRequest, (await Restore(deletion, "   ")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Restore(deletion, new string('x', 60))).StatusCode);
        Assert.Single(await Deletions()); // still there after every refusal

        Assert.Equal("Video 2", (await Restored(kind, " Video 2 ")).GetProperty("name").GetString());
        Assert.Empty(await Deletions());
        var db = NewContext();
        var names = kind switch
        {
            "Label" => db.Labels.Select(l => l.Name).ToList(), "Field" => db.CustomFields.Select(f => f.Name).ToList(), _ => db.DescriptionTemplates.Select(t => t.Name).ToList(),
        };
        Assert.Equal(["Video 2", "video"], names.Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("Label", "LABEL_LIMIT", Label.MaxPerBoard)]
    [InlineData("Field", "FIELD_LIMIT", CustomField.MaxPerBoard)]
    [InlineData("Template", "TEMPLATE_LIMIT", DescriptionTemplate.MaxPerBoard)]
    public async Task A_deleted_one_makes_room_and_doesnt_come_back_over_the_limit(string kind, string code, int max)
    {
        await SetUpAsync();
        var (path, id) = kind switch
        {
            "Label" => ("labels", await AddLabel("Old")), "Field" => ("fields", await AddField("Old")), _ => ("description-templates", await AddTemplate("Old")),
        };
        var db = NewContext();
        for (var i = 1; i < max; i++)
        {
            var (name, key) = ($"N{i}", Guid.NewGuid());
            if (kind == "Label") db.Labels.Add(new Label { Id = key, BoardId = _board.Id, Name = name, NormalizedName = name });
            else if (kind == "Field") db.CustomFields.Add(new CustomField { Id = key, BoardId = _board.Id, Name = name, NormalizedName = name });
            else db.DescriptionTemplates.Add(new DescriptionTemplate { Id = key, BoardId = _board.Id, Name = name, NormalizedName = name, Body = "x" });
        }
        await db.SaveChangesAsync();
        await Delete($"{path}/{id}");
        _ = kind switch { "Label" => await AddLabel("New"), "Field" => await AddField("New"), _ => await AddTemplate("New") };

        var r = await Restore(await Only(kind));

        Assert.Equal((HttpStatusCode.Conflict, code), (r.StatusCode, await Code(r)));
    }

    [Fact]
    public async Task A_restored_field_has_its_values_and_options_back()
    {
        await SetUpAsync();
        var board = await Ok(As(_admin).PostAsJsonAsync($"{Url}/fields", new { name = "Channel", type = "Dropdown", options = new[] { "Mail", "Web" } }));
        var channel = board.GetProperty("fields").EnumerateArray().Single(f => f.GetProperty("name").GetString() == "Channel");
        var (field, web) = (Guid.Parse(channel.GetProperty("key").GetString()!), channel.GetProperty("options")[1].GetProperty("id").GetString());
        var ticket = await AddTicket("Launch");
        await Ok(As(_admin).PutAsJsonAsync($"{Url}/tickets/{ticket}/fields/{field}", new { value = web }));

        await Delete($"fields/{field}");
        Assert.Empty((await Ok(As(_member).GetAsync($"{Url}/tickets/{ticket}"))).GetProperty("fields").EnumerateArray());
        Assert.DoesNotContain("Channel", (await Ok(As(_member).GetAsync(Url))).GetRawText());
        Assert.Equal(HttpStatusCode.NotFound, (await As(_member).PutAsJsonAsync($"{Url}/tickets/{ticket}/fields/{field}", new { value = web })).StatusCode);
        await Restored("Field");

        var value = Assert.Single((await Ok(As(_member).GetAsync($"{Url}/tickets/{ticket}"))).GetProperty("fields").EnumerateArray());
        Assert.Equal(web, value.GetProperty("value").GetString());
        Assert.Equal(channel.GetRawText(), (await Ok(As(_member).GetAsync(Url))).GetProperty("fields").EnumerateArray().Single(f => f.GetProperty("key").GetString() == field.ToString()).GetRawText());
    }

    [Fact]
    public async Task A_restored_template_has_its_text_back()
    {
        await SetUpAsync();
        await Delete($"description-templates/{await AddTemplate("Newsletter")}");
        Assert.Empty((await Ok(As(_member).GetAsync($"{Url}/description-templates"))).EnumerateArray());
        await Restored("Template");
        Assert.Equal("<p>Goal</p>", Assert.Single((await Ok(As(_member).GetAsync($"{Url}/description-templates"))).EnumerateArray()).GetProperty("body").GetString());
    }

    [Fact]
    public async Task A_deleted_recurring_ticket_creates_nothing_and_goes_on_from_the_day_it_is_back()
    {
        await SetUpAsync();
        var recurring = await AddRecurring("Daily");
        await Delete($"recurring/{recurring}");
        _time.Advance(TimeSpan.FromDays(5));

        Assert.Equal(0, await Run((RecurringTicketGenerator g) => g.ProcessDueAsync(CancellationToken.None)));
        Assert.Empty((await Ok(As(_member).GetAsync($"{Url}/recurring"))).EnumerateArray());
        Assert.Equal("To Do", (await Restored("RecurringTicket")).GetProperty("column").GetString());

        // Only today's, not the five missed.
        Assert.Equal(1, await Run((RecurringTicketGenerator g) => g.ProcessDueAsync(CancellationToken.None)));
        Assert.Equal(new DateOnly(2026, 12, 19), Assert.Single(NewContext().Tickets).DueDate);
        // Deleted and back on the same day doesn't create today's again.
        await Delete($"recurring/{recurring}");
        await Restored("RecurringTicket");
        Assert.Equal(0, await Run((RecurringTicketGenerator g) => g.ProcessDueAsync(CancellationToken.None)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_image_opens_as_long_as_something_that_isnt_deleted_shows_it(bool copyIsRecurring)
    {
        await SetUpAsync();
        var ticket = await AddTicket("Launch");
        var image = await Upload(ticket, "shared.png", inline: true);
        await SetDescription(ticket, Image(image));
        var copy = copyIsRecurring ? await AddRecurring("Copy") : await AddTicket("Copy");
        if (copyIsRecurring)
            await NewContext().RecurringTasks.Where(r => r.Id == copy).ExecuteUpdateAsync(s => s.SetProperty(r => r.Description, Image(image)));
        else
            await SetDescription(copy, Image(image));

        await Delete($"tickets/{ticket}");
        Assert.Equal(HttpStatusCode.OK, await Download(image)); // the copy shows it
        await Delete(copyIsRecurring ? $"recurring/{copy}" : $"tickets/{copy}");
        Assert.Equal(HttpStatusCode.NotFound, await Download(image));

        // Either one brings it back.
        await Ok(Restore((await Deletions()).Single(d => d.GetProperty("name").GetString() == "Copy").GetProperty("id").GetGuid()));
        Assert.Equal(HttpStatusCode.OK, await Download(image));
    }

    // ---- for good

    [Fact]
    public async Task Removing_a_ticket_for_good_takes_its_comments_and_files_but_not_an_image_a_copy_shows()
    {
        await SetUpAsync();
        var ticket = await AddTicket("Launch");
        var (shared, own) = (await Upload(ticket, "shared.png", inline: true), await Upload(ticket, "own.png", inline: true));
        await SetDescription(ticket, Image(shared) + Image(own));
        var (file, deletedFile) = (await Upload(ticket, "brief.png"), await Upload(ticket, "old.png"));
        await Delete($"attachments/{deletedFile}");
        await Delete($"comments/{await AddComment(ticket, "<p>Hi</p>")}");
        await AddComment(ticket, "<p>Hello</p>");
        await SetDescription(await AddTicket("Copy"), Image(shared));
        await Delete($"tickets/{ticket}");
        Assert.Equal(3, (await Deletions()).Count);

        await Ok(As(_admin).DeleteAsync($"{Url}/deletions/{await Only("Ticket")}"));

        Assert.Empty(await Deletions()); // the comment and file deleted before it went along
        var db = NewContext();
        Assert.False(db.Tickets.IgnoreQueryFilters().Any(t => t.Id == ticket));
        Assert.Empty(db.Comments.IgnoreQueryFilters());
        Assert.Equal([shared], db.Attachments.IgnoreQueryFilters().Select(a => a.Id).ToList());
        Assert.All(new[] { own, file, deletedFile }, id => Assert.False(File.Exists(FileOf(id))));
        Assert.Equal(HttpStatusCode.OK, await Download(shared));
        Assert.Equal("TICKET_NOT_FOUND", await Code(await As(_member).GetAsync($"{Url}/tickets/number/1")));
        var next = await AddTicket("Next");
        Assert.Equal(3, NewContext().Tickets.Single(t => t.Id == next).Number);
    }

    [Fact]
    public async Task Removing_anything_else_for_good_removes_it_and_what_hangs_on_it()
    {
        await SetUpAsync();
        var ticket = await AddTicket("Launch");
        var (label, field) = (await AddLabel("Video"), await AddField("Budget"));
        await Ok(As(_admin).PostAsJsonAsync($"{Url}/tickets/{ticket}/labels", new { labelId = label }));
        await Ok(As(_admin).PutAsJsonAsync($"{Url}/tickets/{ticket}/fields/{field}", new { value = "100" }));
        var file = await Upload(ticket, "brief.png");
        await Delete($"recurring/{await AddRecurring("Daily", "To Do", label)}");
        await Delete($"labels/{label}");
        await Delete($"fields/{field}");
        await Delete($"description-templates/{await AddTemplate("Newsletter")}");
        await Delete($"comments/{await AddComment(ticket, "<p>Hi</p>")}");
        await Delete($"attachments/{file}");

        foreach (var d in await Deletions())
        {
            await Ok(As(_admin).DeleteAsync($"{Url}/deletions/{d.GetProperty("id").GetGuid()}"));
            Assert.Equal("DELETION_NOT_FOUND", await Code(await Restore(d.GetProperty("id").GetGuid())));
        }

        var db = NewContext();
        Assert.Empty(db.Labels.IgnoreQueryFilters());
        Assert.Empty(db.TicketLabels.IgnoreQueryFilters());
        Assert.Empty(db.CustomFields.IgnoreQueryFilters());
        Assert.Empty(db.TicketFieldValues.IgnoreQueryFilters());
        Assert.Empty(db.DescriptionTemplates.IgnoreQueryFilters());
        Assert.Empty(db.RecurringTasks.IgnoreQueryFilters());
        Assert.Empty(db.Comments.IgnoreQueryFilters());
        Assert.Empty(db.Attachments.IgnoreQueryFilters());
        Assert.False(File.Exists(FileOf(file)));
        Assert.Single(db.Tickets);
    }

    [Fact]
    public async Task The_cleanup_removes_what_was_deleted_more_than_30_days_ago_and_nothing_else()
    {
        await SetUpAsync();
        var (old, live, recent) = (await AddTicket("Old"), await AddTicket("Live"), await AddTicket("Recent"));
        var file = await Upload(old, "brief.png");
        await Delete($"labels/{await AddLabel("Video")}");
        await Delete($"tickets/{old}");
        _time.Advance(TimeSpan.FromDays(1));
        await Delete($"tickets/{recent}");

        _time.Advance(TimeSpan.FromDays(29));
        Assert.Equal(0, await Cleanup()); // exactly 30 days: still there
        _time.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(2, await Cleanup());
        Assert.Equal(0, await Cleanup());

        var db = NewContext();
        Assert.Equal(new[] { live, recent }.Order(), db.Tickets.IgnoreQueryFilters().Select(t => t.Id).ToList().Order());
        Assert.Empty(db.Labels.IgnoreQueryFilters());
        Assert.False(File.Exists(FileOf(file)));
        await Restored("Ticket"); // the recent one
        Assert.Equal(HttpStatusCode.OK, (await As(_member).GetAsync($"{Url}/tickets/{recent}")).StatusCode);
    }

    [Fact]
    public async Task One_that_cant_be_removed_doesnt_stop_the_others()
    {
        await SetUpAsync();
        await Delete($"labels/{await AddLabel("Stuck")}");
        _time.Advance(TimeSpan.FromMinutes(1));
        await Delete($"tickets/{await AddTicket("Old")}");
        await Db.Database.ExecuteSqlRawAsync("""
            CREATE FUNCTION refuse() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN RAISE EXCEPTION 'stuck'; END $$;
            CREATE TRIGGER refuse BEFORE DELETE ON "Labels" FOR EACH ROW EXECUTE FUNCTION refuse();
            """);
        _time.Advance(TimeSpan.FromDays(31));

        Assert.Equal(1, await Cleanup());

        Assert.Equal(DeletedKind.Label, Assert.Single(NewContext().Deletions).Kind);
        await Db.Database.ExecuteSqlRawAsync("DROP TRIGGER refuse ON \"Labels\"");
        Assert.Equal(1, await Cleanup());
    }

    [Fact]
    public async Task Deleting_a_board_takes_what_was_deleted_on_it_along()
    {
        await SetUpAsync();
        var (ticket, file) = (await AddTicket("Launch"), Guid.Empty);
        file = await Upload(ticket, "brief.png");
        await Delete($"recurring/{await AddRecurring("Daily", "Review")}");
        await Delete($"labels/{await AddLabel("Video")}");
        await Delete($"tickets/{ticket}");
        await Ok(As(_owner).PostAsync($"{Url}/archive", null));

        await Ok(As(_owner).DeleteAsync(Url));

        var db = NewContext();
        Assert.Empty(db.Deletions);
        Assert.Empty(db.Tickets.IgnoreQueryFilters());
        Assert.Empty(db.RecurringTasks.IgnoreQueryFilters());
        Assert.Empty(db.Attachments.IgnoreQueryFilters());
        Assert.False(File.Exists(FileOf(file)));
    }

    // ---- at the same moment

    [Fact]
    public async Task A_comment_sent_while_the_ticket_is_deleted_isnt_there_after_a_restore_and_tells_nobody()
    {
        await SetUpAsync();
        var ticket = await AddTicket("Launch"); // the admin watches it

        var sent = await WhileWaitingForBoardAsync(_board.Id,
            () => As(_member).PostAsJsonAsync($"{Url}/tickets/{ticket}/comments", new { body = "<p>Too late</p>" }),
            db => db.Tickets.Where(t => t.Id == ticket).MarkDeletedAsync(_time.GetUtcNow(), CancellationToken.None));

        Assert.Equal((HttpStatusCode.NotFound, "TICKET_NOT_FOUND"), (sent.StatusCode, await Code(sent)));
        Assert.Empty(NewContext().Comments);
        Assert.Empty(NewContext().InboxItems.WithDeleted());
        Assert.Empty(NewContext().PendingNotifications);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_file_sent_while_the_ticket_is_deleted_or_archived_is_refused_and_leaves_nothing(bool inline)
    {
        await SetUpAsync();
        var (deleted, archived) = (await AddTicket("Launch"), await AddTicket("Finished"));

        var gone = await WhileWaitingForBoardAsync(_board.Id, () => SendFile(deleted, "brief.png", inline),
            db => db.Tickets.Where(t => t.Id == deleted).MarkDeletedAsync(_time.GetUtcNow(), CancellationToken.None));
        var readOnly = await WhileWaitingForBoardAsync(_board.Id, () => SendFile(archived, "brief.png", inline),
            db => db.Tickets.Where(t => t.Id == archived).ExecuteUpdateAsync(s => s.SetProperty(t => t.IsArchived, true)));

        Assert.Equal((HttpStatusCode.NotFound, "TICKET_NOT_FOUND"), (gone.StatusCode, await Code(gone)));
        Assert.Equal((HttpStatusCode.Conflict, "TICKET_ARCHIVED"), (readOnly.StatusCode, await Code(readOnly)));
        Assert.Empty(NewContext().Attachments.WithDeleted());
        Assert.DoesNotContain(NewContext().TicketActivity, a => a.Type == TicketActivityType.AttachmentAdded);
        Assert.Empty(Directory.GetFiles(Api.AttachmentsPath, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task A_file_deleted_while_its_ticket_is_deleted_goes_with_the_ticket_and_comes_back_with_it()
    {
        await SetUpAsync();
        var ticket = await AddTicket("Launch");
        var file = await Upload(ticket, "brief.png");

        var r = await WhileWaitingForBoardAsync(_board.Id, () => As(_member).DeleteAsync($"{Url}/attachments/{file}"),
            db => db.Tickets.Where(t => t.Id == ticket).MarkDeletedAsync(_time.GetUtcNow(), CancellationToken.None));

        Assert.Equal((HttpStatusCode.NotFound, "ATTACHMENT_NOT_FOUND"), (r.StatusCode, await Code(r)));
        Assert.Empty(NewContext().Deletions);
        Assert.Null(NewContext().Attachments.WithDeleted().Single(a => a.Id == file).DeletedAt);
        Assert.DoesNotContain(TicketActivityType.AttachmentRemoved, Activity(ticket));
    }

    [Fact]
    public async Task Open_boards_hear_of_the_cleanup_once()
    {
        await SetUpAsync();
        await Delete($"labels/{await AddLabel("Video")}");
        await Delete($"labels/{await AddLabel("Print")}");
        Api.Events.BoardsChanged.Clear();

        Assert.Equal(0, await Cleanup());
        Assert.Empty(Api.Events.BoardsChanged);
        _time.Advance(TimeSpan.FromDays(31));
        Assert.Equal(2, await Cleanup());

        Assert.Equal(_board.Id, Assert.Single(Api.Events.BoardsChanged));
    }

    [Fact]
    public async Task Open_boards_hear_of_every_delete_restore_and_removal()
    {
        await SetUpAsync();
        foreach (var (path, kind) in new[]
        {
            ($"labels/{await AddLabel("Video")}", "Label"), ($"fields/{await AddField("Budget")}", "Field"),
            ($"description-templates/{await AddTemplate("Newsletter")}", "Template"), ($"recurring/{await AddRecurring("Daily")}", "RecurringTicket"),
        })
        {
            async Task Heard(Func<Task> change)
            {
                Api.Events.BoardsChanged.Clear();
                await change();
                Assert.True(Api.Events.BoardsChanged.Contains(_board.Id), kind);
            }
            await Heard(() => Delete(path));
            await Heard(() => Restored(kind));
            await Delete(path);
            var id = await Only(kind);
            await Heard(() => Ok(As(_admin).DeleteAsync($"{Url}/deletions/{id}")));
        }
    }

    [Fact]
    public async Task Removing_a_dropdown_option_says_that_deleted_tickets_lose_it_too()
    {
        await SetUpAsync();
        var board = await Ok(As(_admin).PostAsJsonAsync($"{Url}/fields", new { name = "Channel", type = "Dropdown", options = new[] { "Mail", "Web" } }));
        var channel = board.GetProperty("fields").EnumerateArray().Single(f => f.GetProperty("name").GetString() == "Channel");
        var (field, web) = (channel.GetProperty("key").GetString(), channel.GetProperty("options")[1].GetProperty("id").GetString());
        foreach (var title in new[] { "Stays", "Goes" })
            await Ok(As(_admin).PutAsJsonAsync($"{Url}/tickets/{await AddTicket(title)}/fields/{field}", new { value = web }));
        await Delete($"tickets/{NewContext().Tickets.Single(t => t.Title == "Goes").Id}");

        var usage = await Ok(As(_admin).GetAsync($"{Url}/fields/{field}/usage"));

        // An option is gone for good, also from a ticket that can still come back. The field itself can come back too.
        Assert.Equal(2, Assert.Single(usage.GetProperty("options").EnumerateArray()).GetProperty("tickets").GetInt32());
        Assert.Equal(1, usage.GetProperty("tickets").GetInt32());
    }

    [Fact]
    public async Task Two_at_once_do_it_once()
    {
        await SetUpAsync();
        var ticket = await AddTicket("Launch");
        var ids = new List<(string Path, string Kind)>
        {
            ($"comments/{await AddComment(ticket, "<p>Hi</p>")}", "Comment"), ($"attachments/{await Upload(ticket, "brief.png")}", "Attachment"),
            ($"labels/{await AddLabel("Video")}", "Label"), ($"fields/{await AddField("Budget")}", "Field"),
            ($"description-templates/{await AddTemplate("Newsletter")}", "Template"), ($"recurring/{await AddRecurring("Daily")}", "RecurringTicket"),
            ($"tickets/{ticket}", "Ticket"),
        };
        foreach (var (path, kind) in ids)
        {
            var deletes = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => As(_admin).DeleteAsync($"{Url}/{path}")));
            Assert.True(deletes.Count(r => r.IsSuccessStatusCode) == 1 && deletes.Count(r => r.StatusCode == HttpStatusCode.NotFound) == 3,
                $"{kind}: {string.Join(", ", deletes.Select(r => r.StatusCode))}");
            var id = await Only(kind);
            var restores = await Task.WhenAll(Enumerable.Range(0, 3).Select(_ => Restore(id)));
            Assert.True(restores.Count(r => r.IsSuccessStatusCode) == 1 && restores.Count(r => r.StatusCode == HttpStatusCode.NotFound) == 2,
                $"{kind}: {string.Join(", ", restores.Select(r => r.StatusCode))}");
            // Restored or gone for good, never half of both.
            await Delete(path);
            id = await Only(kind); // before the first request: that one may be done already when the second starts
            var restore = Restore(id);
            var remove = As(_admin).DeleteAsync($"{Url}/deletions/{id}");
            await Task.WhenAll(restore, remove);
            Assert.NotEqual((await restore).IsSuccessStatusCode, (await remove).IsSuccessStatusCode);
            if (kind != "Ticket" || (await restore).IsSuccessStatusCode)
                Assert.Empty(await Deletions());
        }
    }

    [Fact]
    public async Task The_list_comes_in_pages_newest_first()
    {
        await SetUpAsync();
        var db = NewContext();
        for (var i = 0; i < DeletionService.PageSize + 5; i++) // pairs with the same time, so a page can end between them
        {
            var id = Guid.NewGuid();
            db.Labels.Add(new Label { Id = id, BoardId = _board.Id, Name = $"L{i}", NormalizedName = $"L{i}", DeletedAt = _time.GetUtcNow().AddMinutes(i / 2) });
            db.Deletions.Record(DeletedKind.Label, _board.Id, id, $"L{i}", _admin.Id, _time.GetUtcNow().AddMinutes(i / 2), Guid.NewGuid());
        }
        await db.SaveChangesAsync();

        var first = await Deletions();
        var last = first[^1];
        var next = (await Ok(As(_admin).GetAsync(
            $"{Url}/deletions?before={Uri.EscapeDataString(last.GetProperty("deletedAt").GetString()!)}&beforeId={last.GetProperty("id").GetString()}"))).EnumerateArray().ToList();

        Assert.Equal((DeletionService.PageSize, 5), (first.Count, next.Count));
        var all = first.Concat(next).ToList();
        Assert.Equal(DeletionService.PageSize + 5, all.Select(d => d.GetProperty("id").GetGuid()).Distinct().Count());
        Assert.Equal(all.Select(d => d.GetProperty("deletedAt").GetDateTimeOffset()).OrderDescending(), all.Select(d => d.GetProperty("deletedAt").GetDateTimeOffset()));
        Assert.Equal(HttpStatusCode.BadRequest, (await As(_admin).GetAsync($"{Url}/deletions?beforeId={Guid.NewGuid()}")).StatusCode);
    }
}
