using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MarketingKanban.Application.Realtime;
using MarketingKanban.Application.Tickets;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;
using MarketingKanban.Domain.Ordering;
using MarketingKanban.Tests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MarketingKanban.Tests.Tickets;

/// <summary>business-rules#Several tickets at once (#257).</summary>
[Collection(DatabaseCollection.Name)]
public class TicketBulkTests(PostgresFixture fixture) : DatabaseTestBase(fixture)
{
    /// <summary>What live boards were told.</summary>
    private sealed class RecordingEvents : IBoardEvents
    {
        public ConcurrentQueue<TicketDto> Cards { get; } = new();
        public ConcurrentQueue<Guid> Boards { get; } = new();
        public Task TicketChangedAsync(TicketDto card, CancellationToken ct = default) { Cards.Enqueue(card); return Task.CompletedTask; }
        public Task TicketDeletedAsync(Guid boardId, Guid ticketId, Guid deletedBy, CancellationToken ct = default) => Task.CompletedTask;
        public Task BoardChangedAsync(Guid boardId, CancellationToken ct = default) { Boards.Enqueue(boardId); return Task.CompletedTask; }
        public Task AccessChangedAsync(Guid userId, CancellationToken ct = default) => Task.CompletedTask;
        public Task SessionsEndedAsync(Guid userId, CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class Factory(string cs, RecordingEvents events) : ApiFactory(cs)
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureServices(services =>
            {
                services.AddTestAuthentication();
                services.AddSingleton<IBoardEvents>(events);
            });
        }
    }

    private readonly RecordingEvents _events = new();
    private Factory? _api;
    private HttpClient As(User user) => (_api ??= CreateApi(cs => new Factory(cs, _events))).CreateClient().As(user.Id);

    private static async Task<JsonElement> Ok(HttpResponseMessage r)
    {
        var text = await r.Content.ReadAsStringAsync();
        Assert.True(r.IsSuccessStatusCode, $"{(int)r.StatusCode} {text}");
        return JsonDocument.Parse(text).RootElement;
    }

    private static async Task Refused(HttpStatusCode status, string code, HttpResponseMessage r)
    {
        var text = await r.Content.ReadAsStringAsync();
        Assert.True(status == r.StatusCode, $"{(int)r.StatusCode} {text}");
        Assert.Equal(code, JsonDocument.Parse(text).RootElement.GetProperty("code").GetString());
    }

    private User _ann = null!, _bob = null!, _carl = null!;
    private Board _soc = null!, _web = null!;

    /// <summary>Ann and Bob are on both boards, Carl on none.</summary>
    private async Task SetUpAsync()
    {
        _ann = await TestUsers.AddAsync(NewContext(), "ann@example.test");
        _bob = await TestUsers.AddAsync(NewContext(), "bob@example.test");
        _carl = await TestUsers.AddAsync(NewContext(), "carl@example.test");
        _soc = await BoardAsync("Social", "SOC", _ann, _bob);
        _web = await BoardAsync("Website", "WEB", _ann, _bob);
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

    private static Guid Col(Board board, string name) => board.Columns.Single(c => c.Name == name).Id;

    private async Task<Guid> Add(string title, string column = "To Do", Board? board = null, string? priority = null, string? due = null) =>
        (await Ok(await As(_ann).PostAsJsonAsync($"/api/boards/{(board ?? _soc).Id}/tickets",
            new { columnId = Col(board ?? _soc, column), title, priority, dueDate = due }))).GetProperty("id").GetGuid();

    private async Task<Guid[]> AddAll(params string[] titles)
    {
        var ids = new List<Guid>();
        foreach (var title in titles)
            ids.Add(await Add(title));
        return [.. ids];
    }

    private Task<HttpResponseMessage> Send(User user, object body, Board? board = null) =>
        As(user).PostAsJsonAsync($"/api/boards/{(board ?? _soc).Id}/tickets/bulk", body);

    private async Task<(int Changed, int Unchanged, int Skipped)> Change(object body, User? user = null)
    {
        var r = await Ok(await Send(user ?? _ann, body));
        return (r.GetProperty("changed").GetArrayLength(), r.GetProperty("unchanged").GetInt32(), r.GetProperty("skipped").GetInt32());
    }

    private Task<HttpResponseMessage> Archive(Guid id) => As(_ann).PostAsync($"/api/boards/{_soc.Id}/tickets/{id}/archive", null);

    private async Task<string[]> Titles(string column)
    {
        var id = Col(_soc, column);
        return await NewContext().Tickets.Where(t => t.ColumnId == id && !t.IsArchived)
            .OrderBy(t => t.Position).ThenBy(t => t.Number).Select(t => t.Title).ToArrayAsync();
    }

    /// <summary>"Move: To Do > Done", one line per activity of this kind, over all tickets.</summary>
    private async Task<string[]> Lines(TicketActivityType type) =>
        await NewContext().TicketActivity.Where(a => a.Type == type).OrderBy(a => a.Ticket.Number).ThenBy(a => a.CreatedAt).ThenBy(a => a.Step)
            .Select(a => $"{a.Ticket.Title}: {a.OldValue ?? "-"} > {a.NewValue ?? "-"}").ToArrayAsync();

    private async Task<string[]> Bell(User user, NotificationEvent e) =>
        await NewContext().InboxItems.Where(i => i.RecipientId == user.Id && i.Event == e).OrderBy(i => i.Ticket.Number)
            .Select(i => $"{i.Ticket.Title} {i.Text}").ToArrayAsync();

    // ---- moving

    [Fact]
    public async Task Moved_to_the_bottom_in_the_order_of_the_board_and_completed()
    {
        await SetUpAsync();
        var (a, b, c) = await Three();
        await Add("old", "Done");
        var d = await Add("d", "In Progress");

        Assert.Equal((3, 0, 0), await Change(new { ticketIds = new[] { d, c, a }, action = "Move", columnId = Col(_soc, "Done") }));

        Assert.Equal(["old", "a", "c", "d"], await Titles("Done")); // not the order they were ticked in
        Assert.Equal(["b"], await Titles("To Do"));
        Assert.Equal(["a: To Do > Done", "c: To Do > Done", "d: In Progress > Done"], await Lines(TicketActivityType.StatusChanged));
        Assert.Equal(0, await NewContext().Tickets.CountAsync(t => t.Title != "b" && t.CompletedAt == null));

        // One that is there already stays where it is.
        Assert.Equal((1, 2, 0), await Change(new { ticketIds = new[] { a, b, c }, action = "Move", columnId = Col(_soc, "Done") }));
        Assert.Equal(["old", "a", "c", "d", "b"], await Titles("Done"));
        await Change(new { ticketIds = new[] { a }, action = "Move", columnId = Col(_soc, "To Do") });
        Assert.Null((await NewContext().Tickets.SingleAsync(t => t.Id == a)).CompletedAt);
    }

    private async Task<(Guid A, Guid B, Guid C)> Three()
    {
        var ids = await AddAll("a", "b", "c");
        return (ids[0], ids[1], ids[2]);
    }

    [Fact]
    public async Task The_watchers_hear_about_each_ticket_not_who_did_it()
    {
        await SetUpAsync();
        var ids = await AddAll("a", "b");
        await Change(new { ticketIds = ids, action = "Assign", userId = _bob.Id });
        await Change(new { ticketIds = ids, action = "Move", columnId = Col(_soc, "Review") });

        Assert.Equal(["a assigned you", "b assigned you"], await Bell(_bob, NotificationEvent.Assigned));
        Assert.Equal(["a moved it from To Do to Review", "b moved it from To Do to Review"], await Bell(_bob, NotificationEvent.StatusChanged));
        Assert.Empty(await NewContext().InboxItems.Where(i => i.RecipientId == _ann.Id).ToListAsync());
    }

    private Task<HttpResponseMessage> Back(User user, Guid column, params object[] tickets) =>
        As(user).PostAsJsonAsync($"/api/boards/{_soc.Id}/tickets/bulk/move-back", new { columnId = column, tickets });

    [Fact]
    public async Task Undo_puts_moved_tickets_back_between_the_neighbours_they_had_also_when_those_moved_along()
    {
        await SetUpAsync();
        var (a, b, c) = await Three();
        var d = await Add("d");
        var e = await Add("e", "In Progress");
        var (toDo, doing, done) = (Col(_soc, "To Do"), Col(_soc, "In Progress"), Col(_soc, "Done"));
        await Change(new { ticketIds = new[] { a, b, d, e }, action = "Move", columnId = done });
        Assert.Equal(["c"], await Titles("To Do"));

        var r = await Ok(await Back(_ann, done,
            new { ticketId = a, columnId = toDo, beforeId = (Guid?)null, afterId = (Guid?)b },
            new { ticketId = b, columnId = toDo, beforeId = (Guid?)a, afterId = (Guid?)c },
            new { ticketId = d, columnId = toDo, beforeId = (Guid?)c, afterId = (Guid?)null },
            new { ticketId = e, columnId = doing, beforeId = (Guid?)null, afterId = (Guid?)null }));

        Assert.Equal(4, r.GetProperty("changed").GetArrayLength());
        Assert.Equal(["a", "b", "c", "d"], await Titles("To Do"));
        Assert.Equal(["e"], await Titles("In Progress"));
        Assert.Equal(0, await NewContext().Tickets.CountAsync(t => t.CompletedAt != null));
    }

    [Fact]
    public async Task Undo_keeps_the_place_also_when_a_neighbour_does_not_come_back()
    {
        await SetUpAsync();
        var ids = await AddAll("x", "b", "c", "d", "y");
        var (x, b, c, d, y) = (ids[0], ids[1], ids[2], ids[3], ids[4]);
        var (toDo, done) = (Col(_soc, "To Do"), Col(_soc, "Done"));
        object[] from =
        [
            new { ticketId = b, columnId = toDo, beforeId = x, afterId = c },
            new { ticketId = c, columnId = toDo, beforeId = b, afterId = d },
            new { ticketId = d, columnId = toDo, beforeId = c, afterId = y },
        ];
        await Change(new { ticketIds = new[] { b, c, d }, action = "Move", columnId = done });
        await Change(new { ticketIds = new[] { b }, action = "Move", columnId = Col(_soc, "Review") });
        await Ok(await Back(_ann, done, from));
        Assert.Equal(["x", "c", "d", "y"], await Titles("To Do"));

        // The one above them, that hadn't moved, left meanwhile.
        await Change(new { ticketIds = new[] { c, d }, action = "Move", columnId = done });
        Assert.Equal(HttpStatusCode.NoContent, (await As(_ann).DeleteAsync($"/api/boards/{_soc.Id}/tickets/{x}")).StatusCode);
        await Ok(await Back(_ann, done, from));
        Assert.Equal(["c", "d", "y"], await Titles("To Do"));

        // Nobody below them stayed, and something new came at the end.
        await Change(new { ticketIds = new[] { d, y }, action = "Move", columnId = done });
        await Change(new { ticketIds = new[] { d }, action = "Move", columnId = Col(_soc, "Review") });
        await Add("new");
        await Ok(await Back(_ann, done, new { ticketId = d, columnId = toDo, beforeId = c, afterId = y }, new { ticketId = y, columnId = toDo, beforeId = d, afterId = (Guid?)null }));
        Assert.Equal(["c", "y", "new"], await Titles("To Do"));
        await Change(new { ticketIds = new[] { d }, action = "Move", columnId = toDo });

        // Neighbours that point at each other: nonsense, but it must answer.
        await Change(new { ticketIds = new[] { c, d }, action = "Move", columnId = done });
        await Ok(await Back(_ann, done, new { ticketId = b, columnId = toDo, beforeId = c, afterId = c }, new { ticketId = c, columnId = toDo, beforeId = b, afterId = b }));
        Assert.Equal(["c", "new", "y"], (await Titles("To Do")).Order());
    }

    [Fact]
    public async Task Undo_leaves_what_someone_moved_on_archived_or_deleted_meanwhile()
    {
        await SetUpAsync();
        var (a, b, c) = await Three();
        var d = await Add("d");
        var (toDo, done) = (Col(_soc, "To Do"), Col(_soc, "Done"));
        await Change(new { ticketIds = new[] { a, b, c, d }, action = "Move", columnId = done });
        await Change(new { ticketIds = new[] { b }, action = "Move", columnId = Col(_soc, "Review") }, _bob);
        await Ok(await Archive(c));
        Assert.Equal(HttpStatusCode.NoContent, (await As(_ann).DeleteAsync($"/api/boards/{_soc.Id}/tickets/{d}")).StatusCode);

        var r = await Ok(await Back(_ann, done,
            new { ticketId = a, columnId = toDo, beforeId = (Guid?)null, afterId = (Guid?)b },
            new { ticketId = b, columnId = toDo, beforeId = (Guid?)a, afterId = (Guid?)c },
            new { ticketId = c, columnId = toDo, beforeId = (Guid?)b, afterId = (Guid?)null },
            new { ticketId = d, columnId = toDo, beforeId = (Guid?)c, afterId = (Guid?)null }));

        Assert.Equal((1, 3), (r.GetProperty("changed").GetArrayLength(), r.GetProperty("skipped").GetInt32()));
        Assert.Equal(["a"], await Titles("To Do"));
        Assert.Equal(["b"], await Titles("Review"));

        var other = await Add("other", board: _web);
        await Refused(HttpStatusCode.NotFound, "TICKET_NOT_FOUND", await Back(_ann, done, new { ticketId = other, columnId = toDo }));
        await Refused(HttpStatusCode.NotFound, "COLUMN_NOT_FOUND", await Back(_ann, Col(_web, "Done"), new { ticketId = a, columnId = toDo }));
        await Change(new { ticketIds = new[] { a }, action = "Move", columnId = done });
        await Refused(HttpStatusCode.NotFound, "COLUMN_NOT_FOUND", await Back(_ann, done, new { ticketId = a, columnId = Col(_web, "To Do") }));
        await Refused(HttpStatusCode.NotFound, "BOARD_NOT_FOUND", await Back(_carl, done, new { ticketId = a, columnId = toDo }));
    }

    [Fact]
    public async Task A_long_position_key_hands_the_column_fresh_ones_and_keeps_the_order()
    {
        await SetUpAsync();
        var (a, b, c) = await Three();
        var last = await Add("last", "Done");
        await NewContext().Tickets.Where(t => t.Id == last).ExecuteUpdateAsync(s => s.SetProperty(t => t.Position, "z" + new string('z', 60)));

        Assert.Equal((3, 0, 0), await Change(new { ticketIds = new[] { a, b, c }, action = "Move", columnId = Col(_soc, "Done") }));

        Assert.Equal(["last", "a", "b", "c"], await Titles("Done"));
        Assert.True(await NewContext().Tickets.AllAsync(t => t.Position.Length < 20));
        Assert.Contains(_soc.Id, _events.Boards); // every card there has a new position
    }

    [Fact]
    public async Task Undo_into_a_place_without_room_hands_the_column_fresh_keys_and_keeps_the_order()
    {
        await SetUpAsync();
        var ids = await AddAll("x", "b", "c", "d", "y");
        var (toDo, done) = (Col(_soc, "To Do"), Col(_soc, "Done"));
        await Change(new { ticketIds = ids[1..4], action = "Move", columnId = done });
        var (low, high) = (FractionalIndex.Between(null, null), FractionalIndex.Between(FractionalIndex.Between(null, null), null));
        while (high.Length <= TicketService.RebalanceLength + 1)
            high = FractionalIndex.Between(low, high);
        await NewContext().Tickets.Where(t => t.Id == ids[0]).ExecuteUpdateAsync(s => s.SetProperty(t => t.Position, low));
        await NewContext().Tickets.Where(t => t.Id == ids[4]).ExecuteUpdateAsync(s => s.SetProperty(t => t.Position, high));

        await Ok(await Back(_ann, done, [.. Enumerable.Range(1, 3).Select(i => new { ticketId = ids[i], columnId = toDo, beforeId = ids[i - 1], afterId = ids[i + 1] })]));

        Assert.Equal(["x", "b", "c", "d", "y"], await Titles("To Do"));
        Assert.True(await NewContext().Tickets.AllAsync(t => t.Position.Length < 20));
    }

    // ---- people, labels, priority, due date

    [Fact]
    public async Task Assigned_and_unassigned_those_who_already_were_not_again()
    {
        await SetUpAsync();
        var (a, b, c) = await Three();
        await Change(new { ticketIds = new[] { b }, action = "Assign", userId = _bob.Id });

        Assert.Equal((2, 1, 0), await Change(new { ticketIds = new[] { a, b, c }, action = "Assign", userId = _bob.Id }));
        Assert.Equal(3, await NewContext().TicketAssignees.CountAsync(x => x.UserId == _bob.Id));
        Assert.Equal(3, await NewContext().TicketWatchers.CountAsync(x => x.UserId == _bob.Id));
        Assert.Equal(3, (await Bell(_bob, NotificationEvent.Assigned)).Length);

        await Ok(await As(_ann).DeleteAsync($"/api/boards/{_soc.Id}/tickets/{c}/assignees/{_bob.Id}"));
        Assert.Equal((2, 1, 0), await Change(new { ticketIds = new[] { a, b, c }, action = "Unassign", userId = _bob.Id }));
        Assert.Empty(await NewContext().TicketAssignees.ToListAsync());
        Assert.Equal(3, (await Lines(TicketActivityType.AssigneeRemoved)).Length);
        Assert.Equal(_bob.Id, (await NewContext().TicketActivity.Where(x => x.Type == TicketActivityType.AssigneeRemoved).FirstAsync()).OldPersonId);

        await Refused(HttpStatusCode.BadRequest, "ASSIGNEE_NOT_ALLOWED", await Send(_ann, new { ticketIds = new[] { a }, action = "Assign", userId = _carl.Id }));
    }

    [Fact]
    public async Task Labels_on_and_off()
    {
        await SetUpAsync();
        var (a, b, c) = await Three();
        var label = (await Ok(await As(_ann).PostAsJsonAsync($"/api/boards/{_soc.Id}/labels", new { name = "Print", color = "Blue" }))).GetProperty("id").GetGuid();
        var foreign = (await Ok(await As(_ann).PostAsJsonAsync($"/api/boards/{_web.Id}/labels", new { name = "Web", color = "Red" }))).GetProperty("id").GetGuid();

        Assert.Equal((2, 0, 0), await Change(new { ticketIds = new[] { a, b }, action = "AddLabel", labelId = label }));
        Assert.Equal((1, 2, 0), await Change(new { ticketIds = new[] { a, b, c }, action = "AddLabel", labelId = label }));
        Assert.Equal((2, 0, 0), await Change(new { ticketIds = new[] { a, c }, action = "RemoveLabel", labelId = label }));

        Assert.Equal(b, (await NewContext().TicketLabels.SingleAsync()).TicketId);
        Assert.Equal(["a: - > Print", "b: - > Print", "c: - > Print"], await Lines(TicketActivityType.LabelAdded));
        Assert.Equal(["a: Print > -", "c: Print > -"], await Lines(TicketActivityType.LabelRemoved));
        await Refused(HttpStatusCode.NotFound, "LABEL_NOT_FOUND", await Send(_ann, new { ticketIds = new[] { a }, action = "AddLabel", labelId = foreign }));
    }

    [Fact]
    public async Task Priority_and_due_date_set_and_taken_off()
    {
        await SetUpAsync();
        var a = await Add("a", priority: "High", due: "2027-02-01");
        var b = await Add("b");
        await Change(new { ticketIds = new[] { a, b }, action = "Assign", userId = _bob.Id });

        Assert.Equal((1, 1, 0), await Change(new { ticketIds = new[] { a, b }, action = "SetPriority", priority = "High" }));
        Assert.Equal((2, 0, 0), await Change(new { ticketIds = new[] { a, b }, action = "SetPriority" }));
        Assert.Equal(["a: High > -", "b: - > High", "b: High > -"], await Lines(TicketActivityType.PriorityChanged));

        Assert.Equal((1, 1, 0), await Change(new { ticketIds = new[] { a, b }, action = "SetDueDate", dueDate = "2027-02-01" }));
        Assert.Equal((2, 0, 0), await Change(new { ticketIds = new[] { a, b }, action = "SetDueDate" }));
        Assert.Equal(["a: 2027-02-01 > -", "b: - > 2027-02-01", "b: 2027-02-01 > -"], await Lines(TicketActivityType.DueDateChanged));
        Assert.Equal(["a removed the due date", "b set the due date to 1 Feb 2027", "b removed the due date"],
            (await Bell(_bob, NotificationEvent.DueDateChanged)).OrderBy(x => x[0]).ThenByDescending(x => x));
        Assert.Equal(0, await NewContext().Tickets.CountAsync(t => t.Priority != null || t.DueDate != null));
    }

    // ---- archive

    [Fact]
    public async Task Archived_and_with_undo_each_back_in_its_place()
    {
        await SetUpAsync();
        var (a, b, c) = await Three();
        Assert.Equal((2, 0, 0), await Change(new { ticketIds = new[] { a, b }, action = "Archive" }));
        Assert.Equal(["c"], await Titles("To Do"));
        Assert.Equal(2, await NewContext().Tickets.CountAsync(t => t.IsArchived && t.ArchivedAt != null));

        await Ok(await As(_bob).PostAsync($"/api/boards/{_soc.Id}/tickets/{b}/restore?inPlace=true", null)); // Bob was first with this one
        Assert.Equal((1, 1, 0), await Change(new { ticketIds = new[] { a, b }, action = "Restore" }));
        Assert.Equal(["a", "b", "c"], await Titles("To Do"));
        Assert.Equal(["a: - > -", "b: - > -"], await Lines(TicketActivityType.Restored));
        Assert.Equal(0, await NewContext().Tickets.CountAsync(t => t.ArchivedAt != null));
        Assert.Equal(2, await NewContext().Tickets.CountAsync(t => t.RestoredAt != null)); // auto-archive counts from here
        Assert.Equal(3, await NewContext().Tickets.CountAsync(t => t.Id == c || t.Position != ""));
    }

    // ---- what it refuses and skips

    [Fact]
    public async Task Archived_and_deleted_ones_are_skipped_and_counted()
    {
        await SetUpAsync();
        var (a, b, c) = await Three();
        await Ok(await Archive(b));
        await As(_ann).DeleteAsync($"/api/boards/{_soc.Id}/tickets/{c}");

        foreach (var body in new object[]
        {
            new { ticketIds = new[] { a, b, c, Guid.NewGuid() }, action = "Move", columnId = Col(_soc, "Review") },
            new { ticketIds = new[] { a, b, c, Guid.NewGuid() }, action = "Assign", userId = _bob.Id },
            new { ticketIds = new[] { a, b, c, Guid.NewGuid() }, action = "SetPriority", priority = "Low" },
            new { ticketIds = new[] { a, b, c, Guid.NewGuid() }, action = "SetDueDate", dueDate = "2027-03-01" },
            new { ticketIds = new[] { a, b, c, Guid.NewGuid() }, action = "Archive" },
        })
            Assert.Equal((1, 0, 3), await Change(body));
        Assert.Equal(0, await NewContext().Tickets.CountAsync(t => t.Id == b && (t.Priority != null || t.DueDate != null)));
        Assert.Equal((0, 0, 2), await Change(new { ticketIds = new[] { b, c }, action = "Archive" }));
    }

    [Fact]
    public async Task A_ticket_of_another_board_refuses_all_of_it()
    {
        await SetUpAsync();
        var a = await Add("a");
        var other = await Add("other", board: _web);
        foreach (var action in new object[]
        {
            new { ticketIds = new[] { a, other }, action = "Move", columnId = Col(_soc, "Done") },
            new { ticketIds = new[] { a, other }, action = "Archive" },
            new { ticketIds = new[] { a, other }, action = "SetPriority", priority = "Low" },
        })
            await Refused(HttpStatusCode.NotFound, "TICKET_NOT_FOUND", await Send(_ann, action));
        await Refused(HttpStatusCode.NotFound, "COLUMN_NOT_FOUND", await Send(_ann, new { ticketIds = new[] { a }, action = "Move", columnId = Col(_web, "Done") }));
        Assert.Equal(0, await NewContext().Tickets.CountAsync(t => t.IsArchived || t.Priority != null || t.CompletedAt != null));
        Assert.Empty(await Lines(TicketActivityType.Archived));
    }

    [Fact]
    public async Task At_most_100_at_least_one_and_a_known_action_with_what_it_needs()
    {
        await SetUpAsync();
        var a = await Add("a");
        foreach (var body in new object[]
        {
            new { ticketIds = Enumerable.Range(0, 101).Select(_ => Guid.NewGuid()), action = "Archive" },
            new { ticketIds = Array.Empty<Guid>(), action = "Archive" },
            new { action = "Archive" },
            new { ticketIds = new[] { a } },
            new { ticketIds = new[] { a }, action = 99 },
            new { ticketIds = new[] { a }, action = "Move" },
            new { ticketIds = new[] { a }, action = "Assign" },
            new { ticketIds = new[] { a }, action = "RemoveLabel" },
            new { ticketIds = new[] { a }, action = "SetPriority", priority = 9 },
        })
            await Refused(HttpStatusCode.BadRequest, "VALIDATION_FAILED", await Send(_ann, body));
        foreach (var tickets in new object?[] { null, Array.Empty<object>(), new object?[] { null } })
            await Refused(HttpStatusCode.BadRequest, "VALIDATION_FAILED",
                await As(_ann).PostAsJsonAsync($"/api/boards/{_soc.Id}/tickets/bulk/move-back", new { columnId = Col(_soc, "Done"), tickets }));
        Assert.Equal((1, 0, 99), await Change(new { ticketIds = Enumerable.Range(0, 99).Select(_ => Guid.NewGuid()).Append(a).Append(a), action = "Archive" })); // twice counts once
    }

    [Fact]
    public async Task Only_for_who_may_edit_tickets_on_this_board()
    {
        await SetUpAsync();
        var a = await Add("a");
        var body = new { ticketIds = new[] { a }, action = "Archive" };
        await Refused(HttpStatusCode.NotFound, "BOARD_NOT_FOUND", await Send(_carl, body));
        Assert.Equal(HttpStatusCode.Unauthorized, (await _api!.CreateClient().PostAsJsonAsync($"/api/boards/{_soc.Id}/tickets/bulk", body)).StatusCode);
        await NewContext().Boards.Where(b => b.Id == _soc.Id).ExecuteUpdateAsync(s => s.SetProperty(b => b.IsArchived, true));
        Assert.False((await Send(_ann, body)).IsSuccessStatusCode); // an archived board is read-only
        Assert.Equal(["a"], await Titles("To Do"));
    }

    // ---- at the same moment, and live

    /// <summary>Somebody else's change that isn't finished when the request comes in, and is a moment later.</summary>
    private async Task<HttpResponseMessage> DuringAsync(FormattableString change, object body)
    {
        await using var db = NewContext();
        await using var tx = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlInterpolatedAsync(change);
        var request = Send(_ann, body);
        await Task.Delay(700);
        Assert.False(request.IsCompleted, "It didn't wait for the other change.");
        await tx.CommitAsync();
        return await request;
    }

    [Fact]
    public async Task Waits_for_someone_who_is_changing_the_order_on_this_board()
    {
        await SetUpAsync();
        var (a, _, _) = await Three();
        // A move by someone else holds the board and puts "b" in Done: "a" must come after it.
        var r = await Ok(await DuringAsync($"""
            WITH board AS (UPDATE "Boards" SET "Name" = "Name" WHERE "Id" = {_soc.Id})
            UPDATE "Tickets" SET "ColumnId" = {Col(_soc, "Done")}, "Position" = 'k' WHERE "Title" = 'b'
            """, new { ticketIds = new[] { a }, action = "Move", columnId = Col(_soc, "Done") }));
        Assert.Equal(1, r.GetProperty("changed").GetArrayLength());
        Assert.Equal(["b", "a"], await Titles("Done"));
    }

    [Fact]
    public async Task Skips_a_ticket_that_is_being_archived_at_that_moment()
    {
        await SetUpAsync();
        var (a, b, _) = await Three();
        // Archiving one ticket doesn't hold the board, only the ticket.
        var r = await Ok(await DuringAsync($"""UPDATE "Tickets" SET "IsArchived" = true, "ArchivedAt" = now() WHERE "Id" = {a}""",
            new { ticketIds = new[] { a, b }, action = "SetPriority", priority = "High" }));
        Assert.Equal((1, 1), (r.GetProperty("changed").GetArrayLength(), r.GetProperty("skipped").GetInt32()));
        Assert.Equal(["b: - > High"], await Lines(TicketActivityType.PriorityChanged));
    }

    [Fact]
    public async Task Two_people_at_the_same_moment_both_finish_and_nothing_is_lost()
    {
        await SetUpAsync();
        var ids = await AddAll([.. Enumerable.Range(1, 12).Select(i => $"t{i:00}")]);
        var (annClient, bobClient) = (As(_ann), As(_bob));
        var url = $"/api/boards/{_soc.Id}/tickets";
        var version = (await Ok(await annClient.GetAsync($"{url}/{ids[0]}"))).GetProperty("version").GetUInt32();
        var all = await Task.WhenAll(
            annClient.PostAsJsonAsync($"{url}/bulk", new { ticketIds = ids, action = "Move", columnId = Col(_soc, "Done") }),
            bobClient.PostAsJsonAsync($"{url}/bulk", new { ticketIds = ids.Reverse(), action = "Move", columnId = Col(_soc, "Review") }),
            bobClient.PostAsJsonAsync($"{url}/bulk", new { ticketIds = ids.Take(6), action = "Archive" }),
            annClient.PostAsJsonAsync($"{url}/bulk", new { ticketIds = ids.Skip(3), action = "SetPriority", priority = "Urgent" }),
            annClient.PostAsync($"{url}/{ids[11]}/archive", null),
            bobClient.PutAsJsonAsync($"{url}/{ids[0]}", new { title = "Renamed", description = "", dueDate = (string?)null, priority = "Low", version }));

        Assert.All(all.Take(5), r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        Assert.Contains(all[5].StatusCode, new[] { HttpStatusCode.OK, HttpStatusCode.Conflict }); // someone else changed it, or not yet
        var tickets = await NewContext().Tickets.Include(t => t.Column).ToListAsync();
        Assert.Equal(7, tickets.Count(t => t.IsArchived));
        Assert.Single(tickets.Where(t => !t.IsArchived).Select(t => t.Column.Name).Distinct()); // whoever was last
        Assert.All(tickets, t => Assert.Equal(t.Column.Name == "Done", t.CompletedAt != null));
        Assert.Equal(tickets.Count, tickets.Select(t => (t.ColumnId, t.Position)).Distinct().Count());
    }

    [Fact]
    public async Task Live_boards_get_a_few_cards_one_by_one_and_reload_for_many()
    {
        await SetUpAsync();
        var ids = await AddAll([.. Enumerable.Range(1, 11).Select(i => $"t{i}")]);
        _events.Cards.Clear();
        _events.Boards.Clear();
        await Change(new { ticketIds = ids.Take(10), action = "SetPriority", priority = "Low" });
        Assert.Equal((10, 0), (_events.Cards.Count, _events.Boards.Count));
        Assert.All(_events.Cards, c => Assert.Null(c.Description));
        _events.Cards.Clear();
        await Change(new { ticketIds = ids, action = "SetPriority", priority = "High" });
        Assert.Equal((0, 1), (_events.Cards.Count, _events.Boards.Count));
        await Change(new { ticketIds = ids, action = "SetPriority", priority = "High" }); // nothing changed: nobody has to know
        Assert.Equal((0, 1), (_events.Cards.Count, _events.Boards.Count));
    }
}
