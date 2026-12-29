using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MarketingKanban.Application.Abstractions;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;
using MarketingKanban.Tests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;

namespace MarketingKanban.Tests.Tickets;

[Collection(DatabaseCollection.Name)]
public class TicketTests(PostgresFixture fixture) : DatabaseTestBase(fixture)
{
    private sealed class Factory(string cs) : ApiFactory(cs)
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureServices(services => services.AddTestAuthentication());
        }
    }

    private ApiFactory? _api;
    private HttpClient As(User user) => (_api ??= CreateApi(cs => new Factory(cs))).CreateClient().As(user.Id);

    private static async Task<JsonElement> Json(HttpResponseMessage r) =>
        JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement;

    private static async Task<string?> Code(HttpResponseMessage r) => (await Json(r)).GetProperty("code").GetString();

    private async Task<Board> AddBoardAsync(string prefix, bool archived = false, int ticketCounter = 0,
        params (User User, BoardRole Role)[] members)
    {
        var board = new Board
        {
            Id = Guid.NewGuid(), Name = $"{prefix} board", Prefix = prefix, IsArchived = archived,
            TicketCounter = ticketCounter, CreatedAt = DateTimeOffset.UtcNow,
        };
        foreach (var (name, category, position) in Column.Defaults)
            board.Columns.Add(new Column { Id = Guid.NewGuid(), Name = name, Category = category, Position = position });
        foreach (var (user, role) in members)
            board.Members.Add(new BoardMember { UserId = user.Id, Role = role, AddedAt = DateTimeOffset.UtcNow });
        var db = NewContext();
        db.Boards.Add(board);
        await db.SaveChangesAsync();
        return board;
    }

    private async Task<(User Member, Board Board)> BoardWithMemberAsync(string prefix = "MKT", int ticketCounter = 0)
    {
        var member = await TestUsers.AddAsync(NewContext(), $"member-{prefix.ToLowerInvariant()}@example.test");
        return (member, await AddBoardAsync(prefix, false, ticketCounter, (member, BoardRole.Member)));
    }

    private async Task<Guid> ColumnId(Board board, string name) =>
        await NewContext().Columns.Where(c => c.BoardId == board.Id && c.Name == name).Select(c => c.Id).SingleAsync();

    private static Task<HttpResponseMessage> Create(HttpClient c, Board b, Guid columnId, string title, string? dueDate = null, object? priority = null) =>
        c.PostAsJsonAsync($"/api/boards/{b.Id}/tickets", new { columnId, title, dueDate, priority });

    private static Task<HttpResponseMessage> Update(HttpClient c, Board b, Guid id, string title, string? dueDate, object? priority, uint version) =>
        c.PutAsJsonAsync($"/api/boards/{b.Id}/tickets/{id}", new { title, description = "", dueDate, priority, version });

    private async Task<JsonElement> CreateOk(HttpClient c, Board b, string column = "To Do", string title = "Ticket")
    {
        var response = await Create(c, b, await ColumnId(b, column), title);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await Json(response);
    }

    private static Guid Id(JsonElement t) => t.GetProperty("id").GetGuid();
    private static uint Version(JsonElement t) => t.GetProperty("version").GetUInt32();

    private async Task<List<(TicketActivityType Type, string? Old, string? New)>> ActivityOf(Guid ticketId) =>
        (await NewContext().TicketActivity.Where(a => a.TicketId == ticketId).OrderBy(a => a.CreatedAt).ThenBy(a => a.Step)
            .Select(a => new { a.Type, a.OldValue, a.NewValue }).ToListAsync())
        .Select(a => (a.Type, a.OldValue, a.NewValue)).ToList();

    [Fact]
    public async Task A_board_member_creates_a_ticket_at_the_bottom_of_a_column_with_the_next_key()
    {
        var (member, board) = await BoardWithMemberAsync();
        var toDo = await ColumnId(board, "To Do");

        var first = await Create(As(member), board, toDo, "  Launch post ", "2027-01-15", "High");
        var second = await CreateOk(As(member), board, title: "Second");

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        var ticket = await Json(first);
        Assert.Equal("MKT-001", ticket.GetProperty("key").GetString());
        Assert.Equal("Launch post", ticket.GetProperty("title").GetString());
        Assert.Equal("2027-01-15", ticket.GetProperty("dueDate").GetString());
        Assert.Equal("High", ticket.GetProperty("priority").GetString());
        Assert.Equal(toDo, ticket.GetProperty("columnId").GetGuid());
        Assert.Equal(JsonValueKind.Null, ticket.GetProperty("completedAt").ValueKind);
        Assert.Equal(member.Id, ticket.GetProperty("createdBy").GetProperty("id").GetGuid());
        Assert.Equal($"/api/boards/{board.Id}/tickets/{Id(ticket)}", first.Headers.Location?.AbsolutePath);

        Assert.Equal("MKT-002", second.GetProperty("key").GetString());
        Assert.True(string.CompareOrdinal(ticket.GetProperty("position").GetString(), second.GetProperty("position").GetString()) < 0);
        Assert.Equal(2, (await NewContext().Boards.SingleAsync()).TicketCounter);
        Assert.Equal([(TicketActivityType.Created, null, "Launch post")], await ActivityOf(Id(ticket)));
    }

    [Fact]
    public async Task A_ticket_is_found_by_its_number_on_its_own_board_only()
    {
        var (member, board) = await BoardWithMemberAsync();
        var other = await AddBoardAsync("HR", members: (member, BoardRole.Member));
        var ticket = await CreateOk(As(member), board);
        await As(member).PostAsync($"/api/boards/{board.Id}/tickets/{Id(ticket)}/archive", null);

        var found = await As(member).GetAsync($"/api/boards/{board.Id}/tickets/number/1");
        var elsewhere = await As(member).GetAsync($"/api/boards/{other.Id}/tickets/number/1");
        var missing = await As(member).GetAsync($"/api/boards/{board.Id}/tickets/number/2");

        Assert.Equal(HttpStatusCode.OK, found.StatusCode);
        Assert.Equal(Id(ticket), Id(await Json(found)));
        Assert.True((await Json(found)).GetProperty("isArchived").GetBoolean());
        Assert.Equal("TICKET_NOT_FOUND", await Code(elsewhere));
        Assert.Equal("TICKET_NOT_FOUND", await Code(missing));
    }

    [Fact]
    public async Task Fifty_parallel_creates_on_one_board_get_fifty_distinct_gap_free_numbers()
    {
        var (member, board) = await BoardWithMemberAsync();
        var toDo = await ColumnId(board, "To Do");
        var client = As(member);

        var responses = await Task.WhenAll(Enumerable.Range(1, 50).Select(i => Create(client, board, toDo, $"T{i}")));

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.Created, r.StatusCode));
        var tickets = await NewContext().Tickets.Where(t => t.BoardId == board.Id).ToListAsync();
        Assert.Equal(Enumerable.Range(1, 50), tickets.Select(t => t.Number).Order());
        Assert.Equal(50, tickets.Select(t => t.Position).Distinct().Count());
        Assert.Equal(50, (await NewContext().Boards.SingleAsync()).TicketCounter);
    }

    [Fact]
    public async Task Numbers_are_never_reused_after_a_delete_and_the_activity_goes_with_the_ticket()
    {
        var (member, board) = await BoardWithMemberAsync();
        await CreateOk(As(member), board);
        var second = await CreateOk(As(member), board);

        var delete = await As(member).DeleteAsync($"/api/boards/{board.Id}/tickets/{Id(second)}");
        var third = await CreateOk(As(member), board);

        Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);
        Assert.Equal("MKT-003", third.GetProperty("key").GetString());
        Assert.False(await NewContext().Tickets.AnyAsync(t => t.Id == Id(second)));

        await DeleteForGoodAsync(As(await TestUsers.AddAsync(NewContext(), "owner@example.test", WorkspaceRole.Admin)), Id(second));
        var fourth = await CreateOk(As(member), board);

        Assert.Equal("MKT-004", fourth.GetProperty("key").GetString());
        Assert.False(await NewContext().Tickets.WithDeleted().AnyAsync(t => t.Id == Id(second)));
        Assert.False(await NewContext().TicketActivity.AnyAsync(a => a.TicketId == Id(second)));
    }

    [Fact]
    public async Task Keys_are_padded_to_three_digits_and_grow_past_999()
    {
        var (member, board) = await BoardWithMemberAsync(ticketCounter: 998);

        var keys = new List<string?>();
        for (var i = 0; i < 2; i++)
            keys.Add((await CreateOk(As(member), board)).GetProperty("key").GetString());

        Assert.Equal(["MKT-999", "MKT-1000"], keys);
        Assert.Equal("MKT-001", Ticket.FormatKey("MKT", 1));
        Assert.Equal("MKT-042", Ticket.FormatKey("MKT", 42));
    }

    [Fact]
    public async Task A_ticket_created_in_a_done_column_is_completed()
    {
        var (member, board) = await BoardWithMemberAsync();

        var ticket = await CreateOk(As(member), board, column: "Done");

        Assert.NotEqual(JsonValueKind.Null, ticket.GetProperty("completedAt").ValueKind);
    }

    [Fact]
    public async Task An_edit_logs_each_changed_field_and_a_no_op_edit_changes_nothing()
    {
        var (member, board) = await BoardWithMemberAsync();
        var created = await CreateOk(As(member), board, title: "Draft");

        var edit = await Update(As(member), board, Id(created), "Final", "2027-02-01", "Urgent", Version(created));
        var edited = await Json(edit);
        var again = await Update(As(member), board, Id(created), "Final", "2027-02-01", "Urgent", Version(edited));
        var cleared = await Update(As(member), board, Id(created), "Final", null, null, Version(await Json(again)));

        Assert.Equal(HttpStatusCode.OK, edit.StatusCode);
        Assert.NotEqual(Version(created), Version(edited));
        Assert.Equal(Version(edited), Version(await Json(again)));
        Assert.Equal(HttpStatusCode.OK, cleared.StatusCode);
        Assert.Equal(
            [
                (TicketActivityType.Created, null, "Draft"),
                (TicketActivityType.TitleChanged, "Draft", "Final"),
                (TicketActivityType.DueDateChanged, null, "2027-02-01"),
                (TicketActivityType.PriorityChanged, null, "Urgent"),
                (TicketActivityType.DueDateChanged, "2027-02-01", null),
                (TicketActivityType.PriorityChanged, "Urgent", null),
            ],
            await ActivityOf(Id(created)));
    }

    [Fact]
    public async Task A_stale_edit_is_refused_with_409_and_saves_nothing()
    {
        var (member, board) = await BoardWithMemberAsync();
        var created = await CreateOk(As(member), board, title: "Draft");
        await Update(As(member), board, Id(created), "Theirs", null, null, Version(created));

        var stale = await Update(As(member), board, Id(created), "Mine", null, "Low", Version(created));

        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Equal("TICKET_CHANGED", await Code(stale));
        var stored = await NewContext().Tickets.SingleAsync();
        Assert.Equal(("Theirs", (TicketPriority?)null), (stored.Title, stored.Priority));
    }

    [Fact]
    public async Task Two_edits_of_the_same_version_at_once_save_one_and_refuse_the_other()
    {
        var (member, board) = await BoardWithMemberAsync();
        for (var round = 0; round < 5; round++)
        {
            var created = await CreateOk(As(member), board, title: "Draft");

            var responses = await Task.WhenAll(
                Update(As(member), board, Id(created), "A", null, null, Version(created)),
                Update(As(member), board, Id(created), "B", null, null, Version(created)));

            Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Conflict], responses.Select(r => r.StatusCode).Order());
            Assert.Equal(2, (await ActivityOf(Id(created))).Count); // created + one title change
        }
    }

    [Fact]
    public async Task The_activity_endpoint_lists_newest_first_in_written_order()
    {
        var (member, board) = await BoardWithMemberAsync();
        var created = await CreateOk(As(member), board, title: "Draft");
        await Update(As(member), board, Id(created), "Final", "2027-02-01", "Urgent", Version(created));

        var activity = await Json(await As(member).GetAsync($"/api/boards/{board.Id}/tickets/{Id(created)}/activity"));

        Assert.Equal(["PriorityChanged", "DueDateChanged", "TitleChanged", "Created"],
            activity.EnumerateArray().Select(a => a.GetProperty("type").GetString()));
        Assert.Equal(member.Id, activity[0].GetProperty("actor").GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task Archive_restore_and_delete_racing_an_edit_never_fail_with_500()
    {
        var (member, board) = await BoardWithMemberAsync();
        for (var round = 0; round < 10; round++)
        {
            var t = await CreateOk(As(member), board);
            var url = $"/api/boards/{board.Id}/tickets/{Id(t)}";

            var archiveVsEdit = await Task.WhenAll(
                As(member).PostAsync(url + "/archive", null),
                Update(As(member), board, Id(t), $"Edit {round}", null, null, Version(t)));
            var twoArchives = await Task.WhenAll(As(member).PostAsync(url + "/restore", null), As(member).PostAsync(url + "/restore", null));
            var deleteVsEdit = await Task.WhenAll(
                As(member).DeleteAsync(url),
                As(member).DeleteAsync(url),
                Update(As(member), board, Id(t), "Late", null, null, Version(await Json(twoArchives[0]))));

            Assert.Equal(HttpStatusCode.OK, archiveVsEdit[0].StatusCode);
            Assert.Contains(archiveVsEdit[1].StatusCode, new[] { HttpStatusCode.OK, HttpStatusCode.Conflict });
            Assert.All(twoArchives, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
            Assert.Equal([HttpStatusCode.NoContent, HttpStatusCode.NotFound], deleteVsEdit.Take(2).Select(r => r.StatusCode).Order());
            Assert.Contains(deleteVsEdit[2].StatusCode, new[] { HttpStatusCode.OK, HttpStatusCode.Conflict, HttpStatusCode.NotFound });
            Assert.False(await NewContext().Tickets.AnyAsync(x => x.Id == Id(t)));
        }
    }

    [Fact]
    public async Task Two_restores_at_once_log_one_restore()
    {
        var (member, board) = await BoardWithMemberAsync();
        var t = await CreateOk(As(member), board);
        var url = $"/api/boards/{board.Id}/tickets/{Id(t)}";
        await As(member).PostAsync(url + "/archive", null);

        // The board's lock and the check in the UPDATE each stop a second one.
        await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => As(member).PostAsync(url + "/restore", null)));

        Assert.Equal(1, (await ActivityOf(Id(t))).Count(a => a.Type == TicketActivityType.Restored));
    }

    [Fact]
    public async Task Archived_tickets_leave_the_board_are_read_only_and_restore_at_the_bottom_of_their_column()
    {
        var (member, board) = await BoardWithMemberAsync();
        var archived = await CreateOk(As(member), board, title: "Old");
        await CreateOk(As(member), board, title: "Newer");

        var archive = await As(member).PostAsync($"/api/boards/{board.Id}/tickets/{Id(archived)}/archive", null);
        var active = await Json(await As(member).GetAsync($"/api/boards/{board.Id}/tickets"));
        var archivedList = await Json(await As(member).GetAsync($"/api/boards/{board.Id}/tickets?archived=true"));
        var edit = await Update(As(member), board, Id(archived), "Edited", null, null, Version(await Json(archive)));
        var restore = await As(member).PostAsync($"/api/boards/{board.Id}/tickets/{Id(archived)}/restore", null);
        var order = (await Json(await As(member).GetAsync($"/api/boards/{board.Id}/tickets")))
            .EnumerateArray().Select(t => t.GetProperty("title").GetString()).ToList();

        Assert.True((await Json(archive)).GetProperty("isArchived").GetBoolean());
        Assert.Equal(["Newer"], active.EnumerateArray().Select(t => t.GetProperty("title").GetString()));
        Assert.Equal(["Old"], archivedList.EnumerateArray().Select(t => t.GetProperty("title").GetString()));
        Assert.Equal(HttpStatusCode.Conflict, edit.StatusCode);
        Assert.Equal("TICKET_ARCHIVED", await Code(edit));
        Assert.Equal(HttpStatusCode.OK, restore.StatusCode);
        Assert.Equal(["Newer", "Old"], order);
        Assert.Equal(
            [TicketActivityType.Created, TicketActivityType.Archived, TicketActivityType.Restored],
            (await ActivityOf(Id(archived))).Select(a => a.Type));
    }

    [Fact]
    public async Task Undo_of_an_archive_restores_the_ticket_where_it_was()
    {
        var (member, board) = await BoardWithMemberAsync();
        var a = await CreateOk(As(member), board, title: "A");
        var b = await CreateOk(As(member), board, title: "B");
        var c = await CreateOk(As(member), board, title: "C");
        var tickets = $"/api/boards/{board.Id}/tickets";

        await As(member).PostAsync($"{tickets}/{Id(b)}/archive", null);
        // Meanwhile the column changes around it: C goes to the top and D comes in at the bottom.
        await As(member).PostAsJsonAsync($"{tickets}/{Id(c)}/move",
            new { columnId = c.GetProperty("columnId").GetGuid(), beforeId = (Guid?)null, afterId = Id(a) });
        await CreateOk(As(member), board, title: "D");
        var undo = await As(member).PostAsync($"{tickets}/{Id(b)}/restore?inPlace=true", null);
        var order = (await Json(await As(member).GetAsync(tickets)))
            .EnumerateArray().Select(t => t.GetProperty("title").GetString()).ToList();

        Assert.Equal(HttpStatusCode.OK, undo.StatusCode);
        Assert.False((await Json(undo)).GetProperty("isArchived").GetBoolean());
        Assert.Equal(["C", "A", "B", "D"], order);
    }

    [Fact]
    public async Task Undo_after_someone_else_restored_it_changes_nothing()
    {
        var (member, board) = await BoardWithMemberAsync();
        var t = await CreateOk(As(member), board, title: "T");
        var url = $"/api/boards/{board.Id}/tickets/{Id(t)}";
        await As(member).PostAsync(url + "/archive", null);
        var restored = await Json(await As(member).PostAsync(url + "/restore", null));

        var undo = await As(member).PostAsync(url + "/restore?inPlace=true", null);

        Assert.Equal(HttpStatusCode.OK, undo.StatusCode);
        Assert.Equal(restored.GetProperty("position").GetString(), (await Json(undo)).GetProperty("position").GetString());
        Assert.Equal(1, (await ActivityOf(Id(t))).Count(x => x.Type == TicketActivityType.Restored));
    }

    [Fact]
    public async Task The_archived_list_shows_the_most_recently_archived_first()
    {
        var (member, board) = await BoardWithMemberAsync();
        var first = await CreateOk(As(member), board, title: "first");
        var second = await CreateOk(As(member), board, title: "second");
        await CreateOk(As(member), board, title: "active");

        await As(member).PostAsync($"/api/boards/{board.Id}/tickets/{Id(second)}/archive", null);
        await As(member).PostAsync($"/api/boards/{board.Id}/tickets/{Id(first)}/archive", null);
        var list = await Json(await As(member).GetAsync($"/api/boards/{board.Id}/tickets?archived=true"));

        Assert.Equal(["first", "second"], list.EnumerateArray().Select(t => t.GetProperty("title").GetString()));
    }

    [Fact]
    public async Task The_board_list_follows_column_order_then_position()
    {
        var (member, board) = await BoardWithMemberAsync();
        await CreateOk(As(member), board, column: "Done", title: "d");
        await CreateOk(As(member), board, column: "To Do", title: "t1");
        await CreateOk(As(member), board, column: "Backlog", title: "b");
        await CreateOk(As(member), board, column: "To Do", title: "t2");

        var list = await Json(await As(member).GetAsync($"/api/boards/{board.Id}/tickets"));

        Assert.Equal(["b", "t1", "t2", "d"], list.EnumerateArray().Select(t => t.GetProperty("title").GetString()));
    }

    [Fact]
    public async Task A_ticket_or_column_of_another_board_is_404_and_a_board_they_cant_see_is_board_not_found()
    {
        var (member, board) = await BoardWithMemberAsync();
        var other = await AddBoardAsync("HR", members: (member, BoardRole.Member));
        var hidden = await AddBoardAsync("FIN");
        var otherTicket = await CreateOk(As(member), other);
        var outsider = await TestUsers.AddAsync(NewContext(), "outsider@example.test");
        var mine = await CreateOk(As(member), board);
        var url = $"/api/boards/{board.Id}/tickets/{Id(otherTicket)}";

        var responses = new[]
        {
            await As(member).GetAsync(url),
            await As(member).GetAsync(url + "/activity"),
            await Update(As(member), board, Id(otherTicket), "x", null, null, Version(otherTicket)),
            await As(member).PostAsync(url + "/archive", null),
            await As(member).DeleteAsync(url),
        };
        var foreignColumn = await Create(As(member), board, await ColumnId(other, "To Do"), "x");
        var hiddenBoard = await Create(As(member), hidden, await ColumnId(hidden, "To Do"), "x");
        var outsiderGet = await As(outsider).GetAsync($"/api/boards/{board.Id}/tickets/{Id(mine)}");

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.NotFound, r.StatusCode));
        Assert.All(responses, r => Assert.Equal("TICKET_NOT_FOUND", Code(r).Result));
        Assert.Equal("COLUMN_NOT_FOUND", await Code(foreignColumn));
        Assert.Equal((HttpStatusCode.NotFound, "BOARD_NOT_FOUND"), (hiddenBoard.StatusCode, await Code(hiddenBoard)));
        Assert.Equal((HttpStatusCode.NotFound, "BOARD_NOT_FOUND"), (outsiderGet.StatusCode, await Code(outsiderGet)));
        Assert.Equal("Ticket", (await NewContext().Tickets.SingleAsync(t => t.Id == Id(otherTicket))).Title);
        // A failed create hands out no number: the counter rolls back with it.
        Assert.Equal(1, (await NewContext().Boards.SingleAsync(b => b.Id == board.Id)).TicketCounter);
    }

    [Fact]
    public async Task Nothing_can_be_created_on_an_archived_board()
    {
        var member = await TestUsers.AddAsync(NewContext(), "member@example.test");
        var board = await AddBoardAsync("OLD", archived: true, members: (member, BoardRole.Member));

        var response = await Create(As(member), board, await ColumnId(board, "To Do"), "x");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(0, (await NewContext().Boards.SingleAsync()).TicketCounter);
    }

    [Theory]
    [InlineData("   ", null)]
    [InlineData("ok", 99)]
    public async Task An_empty_title_or_unknown_priority_is_refused(string title, int? priority)
    {
        var (member, board) = await BoardWithMemberAsync();

        var response = await Create(As(member), board, await ColumnId(board, "To Do"), title, priority: priority);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.False(await NewContext().Tickets.AnyAsync());
    }

    [Fact]
    public async Task A_column_with_tickets_archived_included_cant_be_deleted()
    {
        var admin = await TestUsers.AddAsync(NewContext(), "admin@example.test");
        var board = await AddBoardAsync("MKT", members: (admin, BoardRole.Admin));
        var ticket = await CreateOk(As(admin), board, column: "Review");
        await As(admin).PostAsync($"/api/boards/{board.Id}/tickets/{Id(ticket)}/archive", null);
        var review = await ColumnId(board, "Review");

        var refused = await As(admin).DeleteAsync($"/api/boards/{board.Id}/columns/{review}");
        await As(admin).DeleteAsync($"/api/boards/{board.Id}/tickets/{Id(ticket)}");
        var allowed = await As(admin).DeleteAsync($"/api/boards/{board.Id}/columns/{review}");

        Assert.Equal((HttpStatusCode.Conflict, "COLUMN_HAS_TICKETS"), (refused.StatusCode, await Code(refused)));
        Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
    }

    [Fact]
    public async Task Recategorising_a_column_into_or_out_of_done_completes_or_reopens_its_tickets()
    {
        var admin = await TestUsers.AddAsync(NewContext(), "admin@example.test");
        var board = await AddBoardAsync("MKT", members: (admin, BoardRole.Admin));
        var ticket = await CreateOk(As(admin), board, column: "Review");
        var review = await ColumnId(board, "Review");
        DateTimeOffset? Completed() => NewContext().Tickets.Single(t => t.Id == Id(ticket)).CompletedAt;

        await As(admin).PutAsJsonAsync($"/api/boards/{board.Id}/columns/{review}", new { name = "Review", category = "Done" });
        var completed = Completed();
        await As(admin).PutAsJsonAsync($"/api/boards/{board.Id}/columns/{review}", new { name = "Approved", category = "Done" });
        var keptWhenStayingDone = Completed();
        await As(admin).PutAsJsonAsync($"/api/boards/{board.Id}/columns/{review}", new { name = "Review", category = "Started" });

        Assert.NotNull(completed);
        Assert.Equal(completed, keptWhenStayingDone);
        Assert.Null(Completed());
    }
}
