using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;
using MarketingKanban.Tests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;

namespace MarketingKanban.Tests.Tickets;

/// <summary>Duplicate (#258). That its images outlive the original is in <see cref="AttachmentTests"/>.</summary>
[Collection(DatabaseCollection.Name)]
public class TicketDuplicateTests(PostgresFixture fixture) : DatabaseTestBase(fixture)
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

    private static async Task<JsonElement> Ok(Task<HttpResponseMessage> call)
    {
        var r = await call;
        Assert.True(r.IsSuccessStatusCode, $"{r.StatusCode} {await r.Content.ReadAsStringAsync()}");
        return r.StatusCode == HttpStatusCode.NoContent ? default : await Json(r);
    }

    private User _ann = null!, _bob = null!, _carl = null!;
    private Board _board = null!;
    private string Url => $"/api/boards/{_board.Id}";

    private async Task SetUpAsync()
    {
        _ann = await TestUsers.AddAsync(NewContext(), "ann@example.test");
        _bob = await TestUsers.AddAsync(NewContext(), "bob@example.test");
        _carl = await TestUsers.AddAsync(NewContext(), "carl@example.test");
        _board = await AddBoardAsync("SOC", (_ann, BoardRole.Admin), (_bob, BoardRole.Member), (_carl, BoardRole.Member));
    }

    private async Task<Board> AddBoardAsync(string prefix, params (User User, BoardRole Role)[] members)
    {
        var board = new Board { Id = Guid.NewGuid(), Name = $"{prefix} board", Prefix = prefix, CreatedAt = DateTimeOffset.UtcNow };
        foreach (var (name, category, position) in Column.Defaults)
            board.Columns.Add(new Column { Id = Guid.NewGuid(), Name = name, Category = category, Position = position });
        foreach (var (user, role) in members)
            board.Members.Add(new BoardMember { UserId = user.Id, Role = role, AddedAt = DateTimeOffset.UtcNow });
        var db = NewContext();
        db.Boards.Add(board);
        await db.SaveChangesAsync();
        return board;
    }

    private Guid Col(string name) => _board.Columns.Single(c => c.Name == name).Id;

    private async Task<Guid> Add(string title, string column = "To Do") =>
        (await Ok(As(_ann).PostAsJsonAsync($"{Url}/tickets", new { columnId = Col(column), title }))).GetProperty("id").GetGuid();

    private Task<HttpResponseMessage> Duplicate(Guid ticket, User? by = null) =>
        As(by ?? _ann).PostAsync($"{Url}/tickets/{ticket}/duplicate", null);

    private async Task<Ticket> CopyOf(Guid ticket, User? by = null)
    {
        var id = (await Ok(Duplicate(ticket, by))).GetProperty("id").GetGuid();
        return await NewContext().Tickets.Include(t => t.Assignees).Include(t => t.Labels).Include(t => t.FieldValues)
            .Include(t => t.Watchers).Include(t => t.Comments).Include(t => t.Attachments).Include(t => t.Activity).AsSplitQuery().SingleAsync(t => t.Id == id);
    }

    private async Task<List<string>> Titles(string column)
    {
        var id = Col(column);
        return await NewContext().Tickets.Where(t => t.ColumnId == id && !t.IsArchived)
            .OrderBy(t => t.Position).ThenBy(t => t.Number).Select(t => t.Title).ToListAsync();
    }

    private async Task<Guid> Field(string name, string type, string value, Guid ticket, params string[] options)
    {
        await Ok(As(_ann).PostAsJsonAsync($"{Url}/fields", new { name, type, options }));
        var field = await NewContext().CustomFields.Include(f => f.Options).SingleAsync(f => f.BoardId == _board.Id && f.Name == name);
        var stored = options.Length > 0 ? field.Options.Single(o => o.Name == value).Id.ToString() : value;
        await Ok(As(_ann).PutAsJsonAsync($"{Url}/tickets/{ticket}/fields/{field.Id}", new { value = stored }));
        return field.Id;
    }

    private async Task<Guid> Label(string name, Guid ticket)
    {
        var id = (await Ok(As(_ann).PostAsJsonAsync($"{Url}/labels", new { name, color = "Blue" }))).GetProperty("id").GetGuid();
        await Ok(As(_ann).PostAsJsonAsync($"{Url}/tickets/{ticket}/labels", new { labelId = id }));
        return id;
    }

    [Fact]
    public async Task A_copy_has_the_content_of_the_original_but_not_its_dates_talk_files_or_history()
    {
        await SetUpAsync();
        var original = await Add("Launch post");
        var image = Attachment.UrlOf(_board.Id, Guid.NewGuid());
        var html = "<h2>Plan</h2><ul data-type=\"taskList\"><li data-checked=\"true\" data-type=\"taskItem\"><label><input type=\"checkbox\" checked=\"checked\"><span></span></label><div><p>Write</p></div></li>"
            + "<li data-checked=\"false\" data-type=\"taskItem\"><label><input type=\"checkbox\"><span></span></label><div><p>Post</p></div></li></ul><img src=\"" + image + "\">";
        var version = (await Ok(As(_ann).GetAsync($"{Url}/tickets/{original}"))).GetProperty("version").GetUInt32();
        await Ok(As(_ann).PutAsJsonAsync($"{Url}/tickets/{original}", new { title = "Launch post", description = html, dueDate = "2027-01-15", priority = "High", version }));
        var label = await Label("Campaign", original);
        var channel = await Field("Channel", "Dropdown", "Web shop", original, "Web shop", "Print");
        var budget = await Field("Budget", "Number", "1250.5", original);
        foreach (var user in new[] { _bob, _carl })
            await Ok(As(_ann).PostAsJsonAsync($"{Url}/tickets/{original}/assignees", new { userId = user.Id }));
        await Ok(As(_bob).PostAsJsonAsync($"{Url}/tickets/{original}/comments", new { body = "<p>Nice</p>" }));
        using var form = new MultipartFormDataContent { { new ByteArrayContent("x"u8.ToArray()), "file", "brief.txt" } };
        await Ok(As(_ann).PostAsync($"{Url}/tickets/{original}/attachments", form));
        await NewContext().BoardMembers.Where(m => m.BoardId == _board.Id && m.UserId == _carl.Id).ExecuteDeleteAsync(); // left, still on the ticket

        var response = await Duplicate(original, by: _bob);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var dto = await Json(response);
        Assert.Equal(("SOC-002", "Launch post (copy)"), (dto.GetProperty("key").GetString(), dto.GetProperty("title").GetString()));
        var copy = await NewContext().Tickets.Include(t => t.Assignees).Include(t => t.Labels).Include(t => t.FieldValues).Include(t => t.Watchers)
            .Include(t => t.Comments).Include(t => t.Attachments).Include(t => t.Activity).AsSplitQuery().SingleAsync(t => t.Number == 2);
        Assert.Equal((TicketPriority.High, null, null), (copy.Priority, copy.DueDate, copy.CompletedAt));
        Assert.Equal((_bob.Id, _bob.Id), (copy.CreatedById, copy.ReporterId));
        Assert.Equal((2, 0, "Plan Write Post"), (copy.ChecklistTotal, copy.ChecklistDone, copy.DescriptionText));
        Assert.Contains("<h2>Plan</h2>", copy.Description);
        Assert.Contains(image, copy.Description);
        Assert.DoesNotContain("checked=", copy.Description);
        Assert.Equal([label], copy.Labels.Select(l => l.LabelId));
        var option = await NewContext().CustomFields.Where(f => f.Id == channel).SelectMany(f => f.Options).SingleAsync(o => o.Name == "Web shop");
        Assert.Equal(new HashSet<(Guid, string?, Guid?)> { (channel, null, option.Id), (budget, "1250.5", null) },
            copy.FieldValues.Select(v => (v.FieldId, v.Value, v.OptionId)).ToHashSet());
        Assert.Equal([_bob.Id], copy.Assignees.Select(a => a.UserId)); // not Carl, who left
        Assert.Equal([_bob.Id], copy.Watchers.Select(w => w.UserId));  // not Ann, who watches the original
        Assert.Empty(copy.Comments);
        Assert.Empty(copy.Attachments);
        var line = Assert.Single(copy.Activity);
        Assert.Equal((TicketActivityType.CreatedAsCopy, "SOC-001", _bob.Id), (line.Type, line.NewValue, line.ActorId!.Value));

        var before = await NewContext().Tickets.SingleAsync(t => t.Number == 1);
        Assert.Equal(("Launch post", 1, new DateOnly(2027, 1, 15)), (before.Title, before.ChecklistDone, before.DueDate!.Value));
    }

    [Fact]
    public async Task Deleted_labels_and_fields_stay_behind()
    {
        await SetUpAsync();
        var original = await Add("t");
        var kept = await Label("Kept", original);
        await Ok(As(_ann).DeleteAsync($"{Url}/labels/{await Label("Deleted", original)}"));
        await Ok(As(_ann).DeleteAsync($"{Url}/fields/{await Field("Note", "Text", "x", original)}"));

        var copy = await CopyOf(original);

        Assert.Equal([kept], await NewContext().TicketLabels.IgnoreQueryFilters().Where(l => l.TicketId == copy.Id).Select(l => l.LabelId).ToListAsync());
        Assert.False(await NewContext().TicketFieldValues.IgnoreQueryFilters().AnyAsync(v => v.TicketId == copy.Id));
    }

    [Theory]
    [InlineData("To Do")]
    [InlineData("In Progress")]
    [InlineData("Backlog")]
    public async Task A_copy_comes_right_below_the_original_in_its_column(string column)
    {
        await SetUpAsync();
        var a = await Add("a", column);
        var archived = await Add("archived", column);
        var b = await Add("b", column);
        await Ok(As(_ann).PostAsync($"{Url}/tickets/{archived}/archive", null));

        await CopyOf(a);
        Assert.Equal(["a", "a (copy)", "b"], await Titles(column));
        await CopyOf(b);
        Assert.Equal(["a", "a (copy)", "b", "b (copy)"], await Titles(column));
        await Ok(As(_ann).PostAsync($"{Url}/tickets/{archived}/restore?inPlace=true", null)); // its spot is still free
        Assert.Equal(["a", "a (copy)", "archived", "b", "b (copy)"], await Titles(column));
    }

    [Fact]
    public async Task A_copy_of_a_done_or_archived_ticket_starts_at_the_bottom_of_the_first_column_not_started_yet()
    {
        await SetUpAsync();
        await Add("existing");
        var done = await Add("done", "Done");
        var archived = await Add("archived", "Review");
        await Ok(As(_ann).PostAsync($"{Url}/tickets/{archived}/archive", null));

        var ofDone = await CopyOf(done);
        var ofArchived = await CopyOf(archived);

        Assert.Equal(["existing", "done (copy)", "archived (copy)"], await Titles("To Do"));
        Assert.All([ofDone, ofArchived], t => Assert.Equal((false, null, null), (t.IsArchived, t.ArchivedAt, t.CompletedAt)));
        Assert.Equal(["done"], await Titles("Done"));
    }

    [Fact]
    public async Task Without_a_column_that_isnt_started_a_copy_of_a_done_ticket_is_still_not_done()
    {
        await SetUpAsync();
        var done = await Add("t", "Done");
        await NewContext().Columns.Where(c => c.Id == Col("To Do")).ExecuteUpdateAsync(u => u.SetProperty(c => c.Category, ColumnCategory.Started));
        Assert.Equal(Col("To Do"), (await CopyOf(done)).ColumnId); // the first started one

        await NewContext().Columns.Where(c => c.BoardId == _board.Id && c.Category == ColumnCategory.Started)
            .ExecuteUpdateAsync(u => u.SetProperty(c => c.Category, ColumnCategory.Done));
        var copy = await CopyOf(done);
        Assert.Equal((Col("Backlog"), null), (copy.ColumnId, copy.CompletedAt));
    }

    public static TheoryData<string, string> LongTitles => new()
    {
        { new string('x', 193), new string('x', 193) + " (copy)" }, // just fits
        { new string('x', 194), new string('x', 192) + "… (copy)" },
        { new string('x', 191) + "🎉🎉🎉🎉", new string('x', 191) + "… (copy)" }, // never half an emoji
        { new string('x', 190) + "  " + new string('y', 8), new string('x', 190) + "… (copy)" },
        { "Launch (copy)", "Launch (copy)" },
    };

    [Theory]
    [MemberData(nameof(LongTitles))]
    public async Task The_title_says_copy_once_and_is_cut_to_make_room_for_it(string title, string expected)
    {
        await SetUpAsync();

        var copy = await CopyOf(await Add(title));

        Assert.Equal(expected, copy.Title);
        Assert.InRange(copy.Title.Length, 1, Ticket.MaxTitleLength);
    }

    [Fact]
    public async Task The_assignees_of_a_copy_are_told_but_not_who_made_it_or_who_only_watches_the_original()
    {
        await SetUpAsync();
        var original = await Add("t");
        foreach (var user in new[] { _ann, _bob })
            await Ok(As(_ann).PostAsJsonAsync($"{Url}/tickets/{original}/assignees", new { userId = user.Id }));
        await Ok(As(_carl).PostAsJsonAsync($"{Url}/tickets/{original}/watchers", new { userId = _carl.Id }));

        var copy = await CopyOf(original);

        var told = await NewContext().InboxItems.Where(i => i.TicketId == copy.Id).ToListAsync();
        Assert.Equal([(_bob.Id, NotificationEvent.Assigned, "assigned you")], told.Select(i => (i.RecipientId, i.Event, i.Text)));
        Assert.Equal([_bob.Id], await NewContext().PendingNotifications.Where(n => n.TicketId == copy.Id).Select(n => n.RecipientId).ToListAsync());
        Assert.Equal(new HashSet<Guid> { _ann.Id, _bob.Id }, copy.Watchers.Select(w => w.UserId).ToHashSet());
    }

    [Fact]
    public async Task The_assignees_keep_their_order()
    {
        await SetUpAsync();
        var original = await Add("t");
        var order = new[] { _carl, _ann, _bob }; // not by name
        foreach (var user in order)
            await Ok(As(_ann).PostAsJsonAsync($"{Url}/tickets/{original}/assignees", new { userId = user.Id }));

        var copy = await Ok(Duplicate(original));

        Assert.Equal(order.Select(u => u.Id), copy.GetProperty("assignees").EnumerateArray().Select(a => a.GetProperty("id").GetGuid()));
    }

    [Fact]
    public async Task Only_who_may_create_tickets_there_can_duplicate_and_a_refusal_uses_no_number()
    {
        await SetUpAsync();
        var outsider = await TestUsers.AddAsync(NewContext(), "outsider@example.test");
        var other = await AddBoardAsync("HR", (_ann, BoardRole.Admin), (outsider, BoardRole.Admin));
        var t = await Add("t");
        async Task<HttpStatusCode> Try(User by, Guid board, Guid ticket) =>
            (await As(by).PostAsync($"/api/boards/{board}/tickets/{ticket}/duplicate", null)).StatusCode;

        Assert.Equal(HttpStatusCode.NotFound, await Try(outsider, _board.Id, t));
        Assert.Equal(HttpStatusCode.NotFound, await Try(_ann, other.Id, t)); // through a board of their own
        Assert.Equal(HttpStatusCode.NotFound, await Try(_ann, _board.Id, Guid.NewGuid()));
        await NewContext().Boards.Where(b => b.Id == _board.Id).ExecuteUpdateAsync(s => s.SetProperty(b => b.IsArchived, true));
        Assert.Equal(HttpStatusCode.Forbidden, await Try(_ann, _board.Id, t)); // read-only for everyone

        Assert.Equal(1, await NewContext().Tickets.CountAsync());
        Assert.Equal([0, 1], await NewContext().Boards.OrderBy(b => b.TicketCounter).Select(b => b.TicketCounter).ToListAsync());
    }

    [Fact]
    public async Task Copies_made_at_the_same_moment_get_their_own_number_and_place()
    {
        await SetUpAsync();
        var t = await Add("t");
        await Add("next");

        var responses = await Task.WhenAll(Enumerable.Range(0, 8).Select(i => Duplicate(t, by: i % 2 == 0 ? _ann : _bob)));

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.Created, r.StatusCode));
        var all = await NewContext().Tickets.ToListAsync();
        Assert.Equal(Enumerable.Range(1, 10), all.Select(x => x.Number).Order());
        Assert.Equal(10, all.Select(x => x.Position).Distinct().Count());
        Assert.Equal(["t", .. Enumerable.Repeat("t (copy)", 8), "next"], await Titles("To Do"));
    }

    [Fact]
    public async Task A_copy_where_the_position_keys_are_long_gives_the_column_short_ones_in_the_same_order()
    {
        await SetUpAsync();
        var top = await Add("top");
        var next = await Add("next");
        // As after hundreds of tickets put into the same gap (see TicketMoveTests).
        await NewContext().Tickets.Where(t => t.Id == top).ExecuteUpdateAsync(u => u.SetProperty(t => t.Position, "a" + new string('0', 48) + "1"));
        await NewContext().Tickets.Where(t => t.Id == next).ExecuteUpdateAsync(u => u.SetProperty(t => t.Position, "a" + new string('0', 48) + "2"));

        await CopyOf(top);

        Assert.Equal(["top", "top (copy)", "next"], await Titles("To Do"));
        Assert.True(await NewContext().Tickets.MaxAsync(t => t.Position.Length) <= 3);
    }
}
