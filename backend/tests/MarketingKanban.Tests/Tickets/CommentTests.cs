using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MarketingKanban.Application.Abstractions;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;
using MarketingKanban.Tests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace MarketingKanban.Tests.Tickets;

/// <summary>business-rules#Comments: ownership, sanitizing, archive and delete, and other boards' ids.</summary>
[Collection(DatabaseCollection.Name)]
public class CommentTests(PostgresFixture fixture) : DatabaseTestBase(fixture)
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

    private static async Task<string?> Code(HttpResponseMessage r) => (await Json(r)).GetProperty("code").GetString();

    private User _boardAdmin = null!, _member = null!, _colleague = null!, _outsider = null!, _workspaceAdmin = null!;
    private Board _board = null!, _other = null!;
    private Guid _ticket, _otherTicket;

    private async Task SetUpAsync()
    {
        _boardAdmin = await TestUsers.AddAsync(NewContext(), "boardadmin@example.test");
        _member = await TestUsers.AddAsync(NewContext(), "member@example.test");
        _colleague = await TestUsers.AddAsync(NewContext(), "colleague@example.test");
        _outsider = await TestUsers.AddAsync(NewContext(), "outsider@example.test");
        _workspaceAdmin = await TestUsers.AddAsync(NewContext(), "admin@example.test", WorkspaceRole.Admin);
        _board = await AddBoardAsync("SOC", _member, _colleague);
        _other = await AddBoardAsync("HR", _outsider);
        _ticket = await AddTicketAsync(_board);
        _otherTicket = await AddTicketAsync(_other);
    }

    private async Task<Board> AddBoardAsync(string prefix, params User[] members)
    {
        var board = new Board { Id = Guid.NewGuid(), Name = prefix, Prefix = prefix, CreatedAt = _time.GetUtcNow() };
        foreach (var (name, category, position) in Column.Defaults)
            board.Columns.Add(new Column { Id = Guid.NewGuid(), Name = name, Category = category, Position = position });
        board.Members.Add(new BoardMember { UserId = _boardAdmin.Id, Role = BoardRole.Admin, AddedAt = _time.GetUtcNow() });
        foreach (var member in members)
            board.Members.Add(new BoardMember { UserId = member.Id, Role = BoardRole.Member, AddedAt = _time.GetUtcNow() });
        var db = NewContext();
        db.Boards.Add(board);
        await db.SaveChangesAsync();
        return board;
    }

    private async Task<Guid> AddTicketAsync(Board board)
    {
        var column = await NewContext().Columns.Where(c => c.BoardId == board.Id && c.Name == "To Do").Select(c => c.Id).SingleAsync();
        var r = await As(_boardAdmin).PostAsJsonAsync($"/api/boards/{board.Id}/tickets", new { columnId = column, title = "Launch" });
        return (await Json(r)).GetProperty("id").GetGuid();
    }

    private Task<HttpResponseMessage> Add(string body, User? by = null, Guid? ticket = null, Board? board = null) =>
        As(by ?? _member).PostAsJsonAsync($"/api/boards/{(board ?? _board).Id}/tickets/{ticket ?? _ticket}/comments", new { body });

    private async Task<Guid> AddId(string body, User? by = null) =>
        (await Json(await Add(body, by))).GetProperty("id").GetGuid();

    private Task<HttpResponseMessage> Edit(Guid id, string body, User? by = null, Board? board = null) =>
        As(by ?? _member).PutAsJsonAsync($"/api/boards/{(board ?? _board).Id}/comments/{id}", new { body });

    private Task<HttpResponseMessage> Delete(Guid id, User? by = null, Board? board = null) =>
        As(by ?? _member).DeleteAsync($"/api/boards/{(board ?? _board).Id}/comments/{id}");

    private async Task<JsonElement> List(User? by = null) =>
        await Json(await As(by ?? _member).GetAsync($"/api/boards/{_board.Id}/tickets/{_ticket}/comments"));

    [Fact]
    public async Task Add_and_list_newest_first_with_an_activity_row_each()
    {
        await SetUpAsync();

        var r = await Add("<p>First</p>");
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var created = await Json(r);
        Assert.Equal("<p>First</p>", created.GetProperty("body").GetString());
        Assert.Equal(_member.Id, created.GetProperty("author").GetProperty("id").GetGuid());
        Assert.Equal("member", created.GetProperty("author").GetProperty("displayName").GetString());
        Assert.Equal(JsonValueKind.Null, created.GetProperty("editedAt").ValueKind);
        Assert.True(created.GetProperty("canEdit").GetBoolean());
        Assert.True(created.GetProperty("canDelete").GetBoolean());
        _time.Advance(TimeSpan.FromMinutes(1));
        await Add("<p>Second</p>", _colleague);

        var list = (await List()).EnumerateArray().Select(c => c.GetProperty("body").GetString()).ToList();
        Assert.Equal(["<p>Second</p>", "<p>First</p>"], list);
        var activity = NewContext().TicketActivity.Where(a => a.TicketId == _ticket && a.Type == TicketActivityType.CommentAdded)
            .Select(a => a.ActorId!.Value).ToList();
        Assert.Equal(new[] { _member.Id, _colleague.Id }.Order(), activity.Order());
    }

    [Fact]
    public async Task The_body_is_sanitized_and_an_empty_one_is_refused()
    {
        await SetUpAsync();

        var created = await Json(await Add("<h1>Big</h1><p onclick=\"x()\">hi<script>alert(1)</script></p>"));
        var body = created.GetProperty("body").GetString()!;
        Assert.DoesNotContain("<h1", body);
        Assert.DoesNotContain("onclick", body);
        Assert.DoesNotContain("script", body);
        Assert.Contains("Big", body);

        foreach (var empty in new[] { "", "<p></p>", "<p> </p>", "<script>alert(1)</script>" })
        {
            var r = await Add(empty);
            Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
            Assert.True((await Json(r)).GetProperty("errors").TryGetProperty("body", out _), empty);
        }
        var tooLong = await Add("<p>" + new string('x', Comment.MaxBodyLength) + "</p>");
        Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);
    }

    [Fact]
    public async Task Only_the_author_edits_and_the_comment_shows_it_was_edited()
    {
        await SetUpAsync();
        var id = await AddId("<p>Draft</p>");
        _time.Advance(TimeSpan.FromMinutes(3));

        var edited = await Json(await Edit(id, "<p>Final</p>"));
        Assert.Equal("<p>Final</p>", edited.GetProperty("body").GetString());
        Assert.Equal(_time.GetUtcNow(), edited.GetProperty("editedAt").GetDateTimeOffset());

        // Not even a Board Admin or a Workspace Admin changes someone else's words.
        foreach (var other in new[] { _colleague, _boardAdmin, _workspaceAdmin })
        {
            var r = await Edit(id, "<p>Hijacked</p>", other);
            Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
            Assert.Equal("COMMENT_NOT_YOURS", await Code(r));
        }
        Assert.Equal("<p>Final</p>", NewContext().Comments.Single(c => c.Id == id).Body);
        // Edits aren't logged: the comment says "edited".
        Assert.Single(NewContext().TicketActivity.Where(a => a.TicketId == _ticket && a.Type == TicketActivityType.CommentAdded));
    }

    [Fact]
    public async Task The_author_deletes_their_own_and_board_admins_delete_any()
    {
        await SetUpAsync();
        var mine = await AddId("<p>Mine</p>");
        var theirs = await AddId("<p>Theirs</p>", _colleague);
        var third = await AddId("<p>Third</p>", _colleague);

        var forbidden = await Delete(theirs);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Assert.Equal("COMMENT_NOT_YOURS", await Code(forbidden));
        var flags = (await List()).EnumerateArray().Single(c => c.GetProperty("id").GetGuid() == theirs);
        Assert.False(flags.GetProperty("canEdit").GetBoolean());
        Assert.False(flags.GetProperty("canDelete").GetBoolean());

        Assert.Equal(HttpStatusCode.NoContent, (await Delete(mine)).StatusCode);
        var adminView = (await List(_boardAdmin)).EnumerateArray().Single(c => c.GetProperty("id").GetGuid() == theirs);
        Assert.False(adminView.GetProperty("canEdit").GetBoolean());
        Assert.True(adminView.GetProperty("canDelete").GetBoolean());
        Assert.Equal(HttpStatusCode.NoContent, (await Delete(theirs, _boardAdmin)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Delete(third, _workspaceAdmin)).StatusCode); // not on the board, still an admin

        Assert.Empty(NewContext().Comments);
        var deleted = NewContext().TicketActivity.Where(a => a.Type == TicketActivityType.CommentDeleted)
            .Select(a => new { a.ActorId, a.OldValue }).ToList();
        Assert.Equal(3, deleted.Count);
        Assert.Contains(deleted, d => d.ActorId == _boardAdmin.Id && d.OldValue == "colleague");
        Assert.Contains(deleted, d => d.ActorId == _member.Id && d.OldValue == "member");

        var again = await Delete(mine);
        Assert.Equal(HttpStatusCode.NotFound, again.StatusCode);
        Assert.Equal("COMMENT_NOT_FOUND", await Code(again));
    }

    [Fact]
    public async Task Other_boards_ids_are_not_found()
    {
        await SetUpAsync();
        var theirs = (await Json(await Add("<p>HR only</p>", _outsider, _otherTicket, _other))).GetProperty("id").GetGuid();
        var ours = await AddId("<p>SOC only</p>");

        // A board the caller isn't on.
        var list = await As(_outsider).GetAsync($"/api/boards/{_board.Id}/tickets/{_ticket}/comments");
        Assert.Equal(HttpStatusCode.NotFound, list.StatusCode);
        Assert.Equal("BOARD_NOT_FOUND", await Code(list));
        Assert.Equal(HttpStatusCode.NotFound, (await Add("<p>x</p>", _outsider)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Delete(ours, _outsider)).StatusCode);

        // Another board's ticket or comment through a board the caller is on.
        var ticket = await Add("<p>x</p>", ticket: _otherTicket);
        Assert.Equal(HttpStatusCode.NotFound, ticket.StatusCode);
        Assert.Equal("TICKET_NOT_FOUND", await Code(ticket));
        Assert.Equal(HttpStatusCode.NotFound,
            (await As(_member).GetAsync($"/api/boards/{_board.Id}/tickets/{_otherTicket}/comments")).StatusCode);
        foreach (var r in new[] { await Edit(theirs, "<p>x</p>", _boardAdmin), await Delete(theirs, _boardAdmin) })
        {
            Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
            Assert.Equal("COMMENT_NOT_FOUND", await Code(r));
        }
        Assert.Equal("<p>HR only</p>", NewContext().Comments.Single(c => c.Id == theirs).Body);
    }

    [Fact]
    public async Task Archived_tickets_keep_their_comments_read_only_and_a_delete_removes_them()
    {
        await SetUpAsync();
        var id = await AddId("<p>Keep me</p>");
        await As(_member).PostAsync($"/api/boards/{_board.Id}/tickets/{_ticket}/archive", null);

        var kept = Assert.Single((await List()).EnumerateArray());
        Assert.False(kept.GetProperty("canEdit").GetBoolean());
        Assert.False(kept.GetProperty("canDelete").GetBoolean());
        foreach (var r in new[] { await Add("<p>x</p>"), await Edit(id, "<p>x</p>"), await Delete(id, _boardAdmin) })
        {
            Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
            Assert.Equal("TICKET_ARCHIVED", await Code(r));
        }

        await As(_member).PostAsync($"/api/boards/{_board.Id}/tickets/{_ticket}/restore", null);
        Assert.Equal(HttpStatusCode.NoContent, (await As(_member).DeleteAsync($"/api/boards/{_board.Id}/tickets/{_ticket}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await As(_member).GetAsync($"/api/boards/{_board.Id}/tickets/{_ticket}/comments")).StatusCode);
        await DeleteForGoodAsync(As(_boardAdmin), _ticket);
        Assert.Empty(NewContext().Comments.WithDeleted());
    }

    [Fact]
    public async Task Commenting_leaves_the_ticket_row_alone_so_an_open_edit_stays_valid()
    {
        await SetUpAsync();
        var before = NewContext().Tickets.AsNoTracking().Single(t => t.Id == _ticket);

        var id = await AddId("<p>Hi</p>");
        await Edit(id, "<p>Hello</p>");

        var after = NewContext().Tickets.AsNoTracking().Single(t => t.Id == _ticket);
        Assert.Equal(before.Version, after.Version);
        Assert.Equal(before.UpdatedAt, after.UpdatedAt);
    }

    [Fact]
    public async Task A_disabled_author_stays_on_their_comments_marked()
    {
        await SetUpAsync();
        await AddId("<p>Bye</p>", _colleague);
        var db = NewContext();
        db.Users.Single(u => u.Id == _colleague.Id).IsDisabled = true;
        await db.SaveChangesAsync();

        var author = Assert.Single((await List()).EnumerateArray()).GetProperty("author");
        Assert.Equal("colleague", author.GetProperty("displayName").GetString());
        Assert.True(author.GetProperty("isDisabled").GetBoolean());
    }
}
