using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;
using MarketingKanban.Tests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;

namespace MarketingKanban.Tests.Tickets;

[Collection(DatabaseCollection.Name)]
public class TicketAssigneeTests(PostgresFixture fixture) : DatabaseTestBase(fixture)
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

    private User _ann = null!, _bob = null!, _admin = null!, _outsider = null!, _gone = null!;
    private Board _board = null!;

    private async Task SetUpAsync()
    {
        _ann = await TestUsers.AddAsync(NewContext(), "ann@example.test");
        _bob = await TestUsers.AddAsync(NewContext(), "bob@example.test");
        _admin = await TestUsers.AddAsync(NewContext(), "admin@example.test", WorkspaceRole.Admin);
        _outsider = await TestUsers.AddAsync(NewContext(), "outsider@example.test");
        _gone = await TestUsers.AddAsync(NewContext(), "gone@example.test", disabled: true);
        _board = new Board { Id = Guid.NewGuid(), Name = "Social", Prefix = "SOC", CreatedAt = DateTimeOffset.UtcNow };
        foreach (var (name, category, position) in Column.Defaults)
            _board.Columns.Add(new Column { Id = Guid.NewGuid(), Name = name, Category = category, Position = position });
        _board.Members.Add(new BoardMember { UserId = _ann.Id, Role = BoardRole.Admin, AddedAt = DateTimeOffset.UtcNow });
        _board.Members.Add(new BoardMember { UserId = _bob.Id, Role = BoardRole.Member, AddedAt = DateTimeOffset.UtcNow });
        _board.Members.Add(new BoardMember { UserId = _gone.Id, Role = BoardRole.Member, AddedAt = DateTimeOffset.UtcNow });
        var db = NewContext();
        db.Boards.Add(_board);
        await db.SaveChangesAsync();
    }

    private string Url(Guid? ticket = null) => ticket is null ? $"/api/boards/{_board.Id}/tickets" : $"/api/boards/{_board.Id}/tickets/{ticket}";

    private async Task<Guid> Col(string name) =>
        await NewContext().Columns.Where(c => c.BoardId == _board.Id && c.Name == name).Select(c => c.Id).SingleAsync();

    private async Task<Guid> Add(string title, string column = "To Do")
    {
        var r = await As(_ann).PostAsJsonAsync(Url(), new { columnId = await Col(column), title });
        return (await Json(r)).GetProperty("id").GetGuid();
    }

    private Task<HttpResponseMessage> Assign(Guid ticket, User who, User? by = null) =>
        As(by ?? _ann).PostAsJsonAsync($"{Url(ticket)}/assignees", new { userId = who.Id });

    private Task<HttpResponseMessage> Unassign(Guid ticket, User who) => As(_ann).DeleteAsync($"{Url(ticket)}/assignees/{who.Id}");

    private static List<string?> Names(JsonElement ticket) =>
        ticket.GetProperty("assignees").EnumerateArray().Select(a => a.GetProperty("displayName").GetString()).ToList();

    private async Task<List<Guid>> AssigneesOf(Guid ticket) =>
        await NewContext().TicketAssignees.Where(a => a.TicketId == ticket).OrderBy(a => a.AssignedAt).Select(a => a.UserId).ToListAsync();

    private async Task<List<(TicketActivityType, string?, string?)>> Activity(Guid ticket) =>
        (await NewContext().TicketActivity.Where(a => a.TicketId == ticket && a.Type != TicketActivityType.Created)
            .OrderBy(a => a.CreatedAt).ThenBy(a => a.Step).Select(a => new { a.Type, a.OldValue, a.NewValue }).ToListAsync())
        .Select(a => (a.Type, a.OldValue, a.NewValue)).ToList();

    [Fact]
    public async Task Members_and_workspace_admins_are_assigned_in_order_and_logged_and_assigning_twice_changes_nothing()
    {
        await SetUpAsync();
        var t = await Add("t");

        await Assign(t, _bob);
        await Assign(t, _admin); // not a member, but sees every board
        var twice = await Assign(t, _bob);

        Assert.Equal(HttpStatusCode.OK, twice.StatusCode);
        Assert.Equal([_bob.DisplayName, _admin.DisplayName], Names(await Json(twice)));
        Assert.Equal([(TicketActivityType.AssigneeAdded, null, _bob.DisplayName), (TicketActivityType.AssigneeAdded, null, _admin.DisplayName)],
            await Activity(t));
    }

    [Fact]
    public async Task Outsiders_disabled_users_and_unknown_ids_are_refused()
    {
        await SetUpAsync();
        var t = await Add("t");

        foreach (var who in new[] { _outsider, _gone, new User { Id = Guid.NewGuid() } })
        {
            var r = await Assign(t, who);
            Assert.Equal((HttpStatusCode.BadRequest, "ASSIGNEE_NOT_ALLOWED"), (r.StatusCode, await Code(r)));
        }
        Assert.Empty(await AssigneesOf(t));
    }

    [Fact]
    public async Task Unassigning_removes_and_logs_and_a_second_time_changes_nothing()
    {
        await SetUpAsync();
        var t = await Add("t");
        await Assign(t, _bob);

        var r = await Unassign(t, _bob);
        await Unassign(t, _bob);

        Assert.Empty(Names(await Json(r)));
        Assert.Equal((TicketActivityType.AssigneeRemoved, _bob.DisplayName, (string?)null), (await Activity(t)).Last());
        Assert.Equal(2, (await Activity(t)).Count);
    }

    [Fact]
    public async Task A_disabled_assignee_stays_on_the_ticket_marked_and_the_picker_leaves_them_out()
    {
        await SetUpAsync();
        var t = await Add("t");
        await Assign(t, _bob);
        await NewContext().Users.Where(u => u.Id == _bob.Id).ExecuteUpdateAsync(u => u.SetProperty(x => x.IsDisabled, true));

        var ticket = await Json(await As(_ann).GetAsync(Url(t)));
        var picker = await Json(await As(_ann).GetAsync($"/api/boards/{_board.Id}/assignable-users"));

        Assert.True(ticket.GetProperty("assignees")[0].GetProperty("isDisabled").GetBoolean());
        Assert.Equal([_admin.DisplayName, _ann.DisplayName],
            picker.EnumerateArray().Select(u => u.GetProperty("displayName").GetString()).Order().ToList());
    }

    [Fact]
    public async Task Archived_tickets_and_people_outside_the_board_cant_change_assignees()
    {
        await SetUpAsync();
        var t = await Add("t");

        var byOutsider = await Assign(t, _bob, _outsider);
        await As(_ann).PostAsync($"{Url(t)}/archive", null);
        var archived = await Assign(t, _bob);

        Assert.Equal((HttpStatusCode.NotFound, "BOARD_NOT_FOUND"), (byOutsider.StatusCode, await Code(byOutsider)));
        Assert.Equal((HttpStatusCode.Conflict, "TICKET_ARCHIVED"), (archived.StatusCode, await Code(archived)));
        Assert.Empty(await AssigneesOf(t));
    }

    [Fact]
    public async Task Parallel_adds_of_one_person_assign_once_and_an_edit_at_the_same_time_still_saves()
    {
        await SetUpAsync();
        for (var round = 0; round < 10; round++)
        {
            var t = await Add($"t{round}");
            var version = (await Json(await As(_ann).GetAsync(Url(t)))).GetProperty("version").GetUInt32();

            var responses = await Task.WhenAll(Assign(t, _bob), Assign(t, _bob),
                As(_ann).PutAsJsonAsync(Url(t), new { title = "edited", description = "", version }));

            Assert.All(responses.Take(2), r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
            Assert.Contains(responses[2].StatusCode, new[] { HttpStatusCode.OK, HttpStatusCode.Conflict });
            Assert.Equal([_bob.Id], await AssigneesOf(t));
        }
    }

    [Fact]
    public async Task Deleting_a_ticket_removes_its_assignments()
    {
        await SetUpAsync();
        var t = await Add("t");
        await Assign(t, _bob);

        await As(_ann).DeleteAsync(Url(t));
        await DeleteForGoodAsync(As(_ann), t);

        Assert.Empty(await AssigneesOf(t));
    }

    [Fact]
    public async Task Leaving_the_board_unassigns_a_member_with_activity_but_a_workspace_admin_stays()
    {
        await SetUpAsync();
        var t = await Add("t");
        await Assign(t, _bob);
        await Assign(t, _admin);
        var db = NewContext();
        db.BoardMembers.Add(new BoardMember { BoardId = _board.Id, UserId = _admin.Id, Role = BoardRole.Member, AddedAt = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();

        Assert.Equal(HttpStatusCode.NoContent, (await As(_ann).DeleteAsync($"/api/boards/{_board.Id}/members/{_bob.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await As(_ann).DeleteAsync($"/api/boards/{_board.Id}/members/{_admin.Id}")).StatusCode);

        Assert.Equal([_admin.Id], await AssigneesOf(t));
        Assert.Equal((TicketActivityType.AssigneeRemoved, _bob.DisplayName, (string?)null), (await Activity(t)).Last());
    }

    [Fact]
    public async Task Removing_a_member_while_someone_assigns_them_never_leaves_them_assigned()
    {
        await SetUpAsync();
        for (var round = 0; round < 10; round++)
        {
            var t = await Add($"t{round}");
            var db = NewContext();
            var temp = await TestUsers.AddAsync(db, $"temp{round}@example.test");
            db.BoardMembers.Add(new BoardMember { BoardId = _board.Id, UserId = temp.Id, Role = BoardRole.Member, AddedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();

            var responses = await Task.WhenAll(Assign(t, temp), As(_ann).DeleteAsync($"/api/boards/{_board.Id}/members/{temp.Id}"));

            Assert.Equal(HttpStatusCode.NoContent, responses[1].StatusCode);
            Assert.Contains(responses[0].StatusCode, new[] { HttpStatusCode.OK, HttpStatusCode.BadRequest });
            Assert.Empty(await AssigneesOf(t));
        }
    }

    private Task<HttpResponseMessage> Demote(User who) => As(_admin).PutAsJsonAsync($"/api/users/{who.Id}/role", new { role = "Member" });

    /// <summary>A second board, where <paramref name="member"/> is on, with one ticket. Returns the ticket.</summary>
    private async Task<Guid> OtherBoardAsync(User member)
    {
        var other = new Board { Id = Guid.NewGuid(), Name = "Other", Prefix = "OTH", CreatedAt = DateTimeOffset.UtcNow };
        var column = new Column { Id = Guid.NewGuid(), Name = "To Do", Category = ColumnCategory.Unstarted, Position = "a0" };
        other.Columns.Add(column);
        other.Members.Add(new BoardMember { UserId = member.Id, Role = BoardRole.Member, AddedAt = DateTimeOffset.UtcNow });
        var db = NewContext();
        db.Boards.Add(other);
        await db.SaveChangesAsync();
        var made = await As(_admin).PostAsJsonAsync($"/api/boards/{other.Id}/tickets", new { columnId = column.Id, title = "Elsewhere" });
        var ticket = (await Json(made)).GetProperty("id").GetGuid();
        Assert.True((await As(_admin).PostAsJsonAsync($"/api/boards/{other.Id}/tickets/{ticket}/assignees", new { userId = member.Id })).IsSuccessStatusCode);
        return ticket;
    }

    [Fact]
    public async Task A_workspace_admin_made_a_member_keeps_only_the_tickets_of_boards_they_are_on()
    {
        await SetUpAsync();
        var lead = await TestUsers.AddAsync(NewContext(), "lead@example.test", WorkspaceRole.Admin);
        var here = await Add("t");
        await Assign(here, lead);
        await Assign(here, _bob);
        var there = await OtherBoardAsync(lead);
        var recurring = await As(_admin).PostAsJsonAsync($"/api/boards/{_board.Id}/recurring", new
        {
            title = "Weekly report", columnId = await Col("To Do"), frequency = "Daily", interval = 1, startDate = "2099-01-04",
            assigneeIds = new[] { lead.Id, _bob.Id }, labelIds = Array.Empty<Guid>(),
        });
        Assert.True(recurring.IsSuccessStatusCode, await recurring.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.OK, (await Demote(lead)).StatusCode);

        Assert.Equal([_bob.Id], await AssigneesOf(here));
        Assert.Equal([lead.Id], await AssigneesOf(there));
        Assert.Equal((TicketActivityType.AssigneeRemoved, lead.DisplayName, (string?)null), (await Activity(here)).Last());
        Assert.Equal([_bob.Id], await NewContext().RecurringTasks.SelectMany(r => r.Assignees).Select(a => a.UserId).ToListAsync());
        Assert.Equal([there], await NewContext().TicketWatchers.Where(w => w.UserId == lead.Id).Select(w => w.TicketId).ToListAsync());
    }

    [Fact]
    public async Task A_member_made_an_admin_keeps_everything()
    {
        await SetUpAsync();
        var t = await Add("t");
        await Assign(t, _bob);
        Assert.Equal(HttpStatusCode.OK, (await As(_admin).PutAsJsonAsync($"/api/users/{_bob.Id}/role", new { role = "Admin" })).StatusCode);
        Assert.Equal([_bob.Id], await AssigneesOf(t));
    }

    [Fact]
    public async Task Demoting_an_admin_while_someone_assigns_them_never_leaves_them_assigned()
    {
        await SetUpAsync();
        for (var round = 0; round < 10; round++)
        {
            var t = await Add($"t{round}");
            var lead = await TestUsers.AddAsync(NewContext(), $"lead{round}@example.test", WorkspaceRole.Admin);

            var responses = await Task.WhenAll(Assign(t, lead), Demote(lead));

            Assert.Equal(HttpStatusCode.OK, responses[1].StatusCode);
            Assert.Contains(responses[0].StatusCode, new[] { HttpStatusCode.OK, HttpStatusCode.BadRequest });
            Assert.Empty(await AssigneesOf(t));
        }
    }

    // Lane drags (board grouped by assignee): business-rules#Swimlanes.

    private Task<HttpResponseMessage> MoveLane(Guid t, Guid column, Guid? from, Guid? to) =>
        As(_ann).PostAsJsonAsync($"{Url(t)}/move", new { columnId = column, lane = new { from, to } });

    [Fact]
    public async Task A_lane_drag_reassigns_a_single_assignee_ticket_and_can_change_status_with_it()
    {
        await SetUpAsync();
        var t = await Add("t");
        await Assign(t, _bob);

        var toAnn = await MoveLane(t, await Col("Review"), _bob.Id, _ann.Id);
        var toNobody = await MoveLane(t, await Col("Review"), _ann.Id, null);
        var fromNobody = await MoveLane(t, await Col("Review"), null, _bob.Id);

        Assert.Equal([_ann.DisplayName], Names(await Json(toAnn)));
        Assert.Equal(await Col("Review"), (await Json(toAnn)).GetProperty("columnId").GetGuid());
        Assert.Empty(Names(await Json(toNobody)));
        Assert.Equal([_bob.Id], await AssigneesOf(t));
        Assert.Equal(HttpStatusCode.OK, fromNobody.StatusCode);
        Assert.Contains((TicketActivityType.StatusChanged, "To Do", "Review"), await Activity(t));
    }

    [Fact]
    public async Task A_lane_drag_is_refused_for_several_assignees_a_stale_lane_and_an_outsider_and_nothing_moves()
    {
        await SetUpAsync();
        var shared = await Add("shared");
        await Assign(shared, _bob);
        await Assign(shared, _ann);
        var single = await Add("single");
        await Assign(single, _bob);

        var multi = await MoveLane(shared, await Col("Review"), _bob.Id, _admin.Id);
        var stale = await MoveLane(single, await Col("Review"), _ann.Id, _admin.Id);
        var outsider = await MoveLane(single, await Col("Review"), _bob.Id, _outsider.Id);

        Assert.Equal((HttpStatusCode.Conflict, "TICKET_MULTI_ASSIGNEE"), (multi.StatusCode, await Code(multi)));
        Assert.Equal((HttpStatusCode.Conflict, "ASSIGNEES_CHANGED"), (stale.StatusCode, await Code(stale)));
        Assert.Equal((HttpStatusCode.BadRequest, "ASSIGNEE_NOT_ALLOWED"), (outsider.StatusCode, await Code(outsider)));
        // The column change ran in the same transaction: rolled back with the refusal.
        var toDo = await Col("To Do");
        Assert.Equal(2, await NewContext().Tickets.CountAsync(x => x.ColumnId == toDo));
        Assert.Equal([_bob.Id], await AssigneesOf(single));
    }

    [Fact]
    public async Task A_multi_assignee_ticket_still_changes_status_within_its_lane()
    {
        await SetUpAsync();
        var shared = await Add("shared");
        await Assign(shared, _bob);
        await Assign(shared, _ann);

        var r = await MoveLane(shared, await Col("Review"), _bob.Id, _bob.Id);

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal(2, Names(await Json(r)).Count);
    }
}
