using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MarketingKanban.Application.Abstractions;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;
using MarketingKanban.Tests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;

namespace MarketingKanban.Tests.Boards;

/// <summary>business-rules#Custom fields: a board's own fields, and filling them in on its tickets (#197).</summary>
[Collection(DatabaseCollection.Name)]
public class CustomFieldTests(PostgresFixture fixture) : DatabaseTestBase(fixture)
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

    private User _admin = null!, _member = null!, _outsider = null!;
    private Board _board = null!, _other = null!;

    private async Task SetUpAsync()
    {
        _admin = await TestUsers.AddAsync(NewContext(), "admin@example.test");
        _member = await TestUsers.AddAsync(NewContext(), "member@example.test");
        _outsider = await TestUsers.AddAsync(NewContext(), "outsider@example.test");
        _board = await AddBoardAsync("MKT", false, (_admin, BoardRole.Admin), (_member, BoardRole.Member));
        _other = await AddBoardAsync("HR", false, (_admin, BoardRole.Admin), (_member, BoardRole.Member));
    }

    private async Task<Board> AddBoardAsync(string prefix, bool archived, params (User User, BoardRole Role)[] members)
    {
        var board = new Board { Id = Guid.NewGuid(), Name = $"{prefix} board", Prefix = prefix, IsArchived = archived, CreatedAt = DateTimeOffset.UtcNow };
        foreach (var (name, category, position) in Column.Defaults)
            board.Columns.Add(new Column { Id = Guid.NewGuid(), Name = name, Category = category, Position = position });
        foreach (var (user, role) in members)
            board.Members.Add(new BoardMember { UserId = user.Id, Role = role, AddedAt = DateTimeOffset.UtcNow });
        var db = NewContext();
        db.Boards.Add(board);
        await db.SaveChangesAsync();
        return board;
    }

    private Task<HttpResponseMessage> AddAsync(User by, Board board, string name, string type = "Text", params string[] options) =>
        As(by).PostAsJsonAsync($"/api/boards/{board.Id}/fields", new { name, type, options });

    /// <summary>Adds it and gives its id, and the ids of its options in order.</summary>
    private async Task<(Guid Id, Guid[] Options)> FieldAsync(string name, string type = "Text", Board? board = null, params string[] options)
    {
        var r = await AddAsync(_admin, board ?? _board, name, type, options);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var field = Named(await Json(r), name);
        return (Guid.Parse(field.GetProperty("key").GetString()!), field.GetProperty("options").ValueKind == JsonValueKind.Null
            ? [] : [.. field.GetProperty("options").EnumerateArray().Select(o => o.GetProperty("id").GetGuid())]);
    }

    private static JsonElement Named(JsonElement board, string name) =>
        board.GetProperty("fields").EnumerateArray().Single(f => f.GetProperty("name").GetString() == name);

    /// <summary>The board's own fields as people see them: "Channel (Dropdown): Mail, Web".</summary>
    private static string[] Own(JsonElement board) => [.. board.GetProperty("fields").EnumerateArray()
        .Where(f => f.GetProperty("name").ValueKind != JsonValueKind.Null)
        .Select(f => $"{f.GetProperty("name").GetString()} ({f.GetProperty("type").GetString()})" + (f.GetProperty("options").ValueKind == JsonValueKind.Null
            ? "" : ": " + string.Join(", ", f.GetProperty("options").EnumerateArray().Select(o => o.GetProperty("name").GetString()))))];

    private async Task<JsonElement> BoardAsync(User? by = null) => await Json(await As(by ?? _member).GetAsync($"/api/boards/{_board.Id}"));

    private async Task<Guid> TicketAsync(Board? board = null)
    {
        var b = board ?? _board;
        var column = await NewContext().Columns.Where(c => c.BoardId == b.Id && c.Name == "To Do").Select(c => c.Id).SingleAsync();
        return (await Json(await As(_member).PostAsJsonAsync($"/api/boards/{b.Id}/tickets", new { columnId = column, title = "Launch" }))).GetProperty("id").GetGuid();
    }

    private Task<HttpResponseMessage> FillAsync(User by, Guid ticket, Guid field, string? value, Board? board = null) =>
        As(by).PutAsJsonAsync($"/api/boards/{(board ?? _board).Id}/tickets/{ticket}/fields/{field}", new { value });

    private static Dictionary<Guid, string> Values(JsonElement ticket) => ticket.GetProperty("fields").EnumerateArray()
        .ToDictionary(v => v.GetProperty("fieldId").GetGuid(), v => v.GetProperty("value").GetString()!);

    private async Task<Dictionary<Guid, string>> ValuesAsync(Guid ticket) =>
        Values(await Json(await As(_member).GetAsync($"/api/boards/{_board.Id}/tickets/{ticket}")));

    private Task<HttpResponseMessage> ChangeAsync(User by, Guid field, string name, object[]? options = null, Guid[]? removed = null, Board? board = null) =>
        As(by).PutAsJsonAsync($"/api/boards/{(board ?? _board).Id}/fields/{field}", new { name, options = options ?? [], removedOptions = removed ?? [] });

    [Fact]
    public async Task Fields_of_every_type_come_after_the_others_and_only_on_their_own_board()
    {
        await SetUpAsync();
        foreach (var type in new[] { "Text", "Number", "Date", "Checkbox" })
            await FieldAsync($" My {type.ToLowerInvariant()} ".Trim(), type);
        await FieldAsync("Channel", "Dropdown", null, "Mail", " Web ");

        var board = await BoardAsync();
        Assert.Equal(["My text (Text)", "My number (Number)", "My date (Date)", "My checkbox (Checkbox)", "Channel (Dropdown): Mail, Web"], Own(board));
        Assert.Equal("assignees", board.GetProperty("fields")[0].GetProperty("key").GetString());
        Assert.Equal(10, board.GetProperty("fields").GetArrayLength());
        Assert.Empty(Own(await Json(await As(_member).GetAsync($"/api/boards/{_other.Id}"))));

        // They are ordered and hidden together with the built-in ones.
        var keys = board.GetProperty("fields").EnumerateArray().Select(f => f.GetProperty("key").GetString()!).Reverse().ToList();
        var arranged = await As(_admin).PutAsJsonAsync($"/api/boards/{_board.Id}/fields", new { fields = keys.Select((key, i) => new { key, isHidden = i == 0 }) });
        var first = (await Json(arranged)).GetProperty("fields")[0];
        Assert.Equal(("Channel", true), (first.GetProperty("name").GetString(), first.GetProperty("isHidden").GetBoolean()));
        // Not with a field of another board.
        var foreign = (await FieldAsync("Budget", "Number", _other)).Id;
        Assert.Equal("FIELDS_CHANGED", await Code(await As(_admin).PutAsJsonAsync($"/api/boards/{_board.Id}/fields", new { fields = new[] { new { key = foreign, isHidden = false } } })));
    }

    [Fact]
    public async Task Names_types_and_options_are_checked()
    {
        await SetUpAsync();
        await FieldAsync("Budget", "Number");
        foreach (var taken in new[] { "budget", "Due date", "LABELS", "title" })
            Assert.Equal("FIELD_NAME_TAKEN", await Code(await AddAsync(_admin, _board, taken)));
        foreach (var name in new[] { "", "   ", "\0", new string('a', 51) })
            Assert.Equal("VALIDATION_FAILED", await Code(await AddAsync(_admin, _board, name)));
        Assert.Equal(HttpStatusCode.BadRequest, (await AddAsync(_admin, _board, "X", "Formula")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await As(_admin).PostAsJsonAsync($"/api/boards/{_board.Id}/fields", new { name = "X", type = 99 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await As(_admin).PostAsJsonAsync($"/api/boards/{_board.Id}/fields", new { name = "X" })).StatusCode);

        async Task<bool> OptionsRefused(string type, params string?[] options) =>
            (await Json(await As(_admin).PostAsJsonAsync($"/api/boards/{_board.Id}/fields", new { name = "X", type, options }))).GetProperty("errors").TryGetProperty("options", out _);
        Assert.True(await OptionsRefused("Dropdown"));
        Assert.True(await OptionsRefused("Dropdown", "Mail", "mail"));
        Assert.True(await OptionsRefused("Dropdown", "Mail", " "));
        Assert.True(await OptionsRefused("Dropdown", "Mail", null));
        Assert.True(await OptionsRefused("Number", "Mail"));
        Assert.Equal(HttpStatusCode.BadRequest, (await AddAsync(_admin, _board, "X", "Dropdown", [.. Enumerable.Range(0, 51).Select(i => $"o{i}")])).StatusCode);
        Assert.Equal(["Budget (Number)"], Own(await BoardAsync()));
    }

    [Fact]
    public async Task A_board_has_at_most_20_also_when_two_are_added_at_once()
    {
        await SetUpAsync();
        var db = NewContext();
        for (var i = 0; i < CustomField.MaxPerBoard - 1; i++)
            db.CustomFields.Add(new CustomField { Id = Guid.NewGuid(), BoardId = _board.Id, Name = $"F{i}", NormalizedName = $"F{i}", CreatedAt = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();

        var both = await Task.WhenAll(AddAsync(_admin, _board, "One"), AddAsync(_admin, _board, "Two"));

        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Conflict], both.Select(r => r.StatusCode).Order());
        Assert.Equal("FIELD_LIMIT", await Code(both.Single(r => !r.IsSuccessStatusCode)));
        await FieldAsync("Elsewhere", board: _other);
    }

    [Fact]
    public async Task Only_board_admins_manage_them()
    {
        await SetUpAsync();
        var (id, _) = await FieldAsync("Budget", "Number");
        foreach (var (user, status) in new[] { (_member, HttpStatusCode.Forbidden), (_outsider, HttpStatusCode.NotFound) })
        {
            Assert.Equal(status, (await AddAsync(user, _board, "X")).StatusCode);
            Assert.Equal(status, (await ChangeAsync(user, id, "X")).StatusCode);
            Assert.Equal(status, (await As(user).GetAsync($"/api/boards/{_board.Id}/fields/{id}/usage")).StatusCode);
            Assert.Equal(status, (await As(user).DeleteAsync($"/api/boards/{_board.Id}/fields/{id}")).StatusCode);
        }
        // Through a board you do manage, another board's field isn't there.
        Assert.Equal("FIELD_NOT_FOUND", await Code(await ChangeAsync(_admin, id, "X", board: _other)));
        Assert.Equal("FIELD_NOT_FOUND", await Code(await As(_admin).GetAsync($"/api/boards/{_other.Id}/fields/{id}/usage")));
        Assert.Equal("FIELD_NOT_FOUND", await Code(await As(_admin).DeleteAsync($"/api/boards/{_other.Id}/fields/{id}")));

        await NewContext().Boards.Where(b => b.Id == _board.Id).ExecuteUpdateAsync(s => s.SetProperty(b => b.IsArchived, true));
        Assert.False((await AddAsync(_admin, _board, "X")).IsSuccessStatusCode);
        Assert.False((await As(_admin).DeleteAsync($"/api/boards/{_board.Id}/fields/{id}")).IsSuccessStatusCode);
        Assert.Equal(["Budget (Number)"], Own(await BoardAsync()));
    }

    [Fact]
    public async Task Filling_in_changing_and_emptying_is_in_the_activity()
    {
        await SetUpAsync();
        var (budget, _) = await FieldAsync("Budget", "Number");
        var (channel, options) = await FieldAsync("Channel", "Dropdown", null, "Mail", "Web");
        var (approved, _) = await FieldAsync("Approved", "Checkbox");
        var ticket = await TicketAsync();
        Assert.Empty(await ValuesAsync(ticket));

        foreach (var (field, value) in new[]
                 {
                     (budget, "1000"), (budget, "1000.00"), (budget, "1250.50"), (channel, options[0].ToString()), (channel, options[1].ToString()),
                     (approved, "true"), (budget, null), (approved, "false"), (approved, null),
                 })
            Assert.Equal(HttpStatusCode.OK, (await FillAsync(_member, ticket, field, value)).StatusCode);

        Assert.Equal(new() { [channel] = options[1].ToString() }, await ValuesAsync(ticket));
        var rows = await Json(await As(_member).GetAsync($"/api/boards/{_board.Id}/tickets/{ticket}/activity"));
        Assert.Equal(["Approved: Yes > No", "Budget: 1250.5 > ", "Approved: No > Yes", "Channel: Mail > Web", "Channel:  > Mail", "Budget: 1000 > 1250.5", "Budget:  > 1000"],
            rows.EnumerateArray().Where(a => a.GetProperty("type").GetString() == "FieldChanged")
                .Select(a => $"{a.GetProperty("fieldName").GetString()}: {a.GetProperty("oldValue").GetString()} > {a.GetProperty("newValue").GetString()}"));

        // A list doesn't carry them, like the watchers.
        var list = await Json(await As(_member).GetAsync($"/api/boards/{_board.Id}/tickets"));
        Assert.Equal(JsonValueKind.Null, list[0].GetProperty("fields").ValueKind);
    }

    [Fact]
    public async Task A_long_text_is_shortened_in_the_activity_without_breaking_a_character()
    {
        await SetUpAsync();
        var (id, _) = await FieldAsync("Notes");
        var ticket = await TicketAsync();
        var text = new string('a', 99) + "😀 and more";
        Assert.Equal(HttpStatusCode.OK, (await FillAsync(_member, ticket, id, text)).StatusCode);

        Assert.Equal(text, (await ValuesAsync(ticket))[id]);
        Assert.Equal(new string('a', 99) + "…", (await NewContext().TicketActivity.SingleAsync(a => a.Type == TicketActivityType.FieldChanged)).NewValue);
    }

    [Fact]
    public async Task Only_values_that_fit_and_only_the_boards_own_fields()
    {
        await SetUpAsync();
        var (budget, _) = await FieldAsync("Budget", "Number");
        var (channel, _) = await FieldAsync("Channel", "Dropdown", null, "Mail");
        var (_, otherOptions) = await FieldAsync("Audience", "Dropdown", null, "Shops");
        var (foreign, _) = await FieldAsync("Salary", "Number", _other);
        var ticket = await TicketAsync();
        var otherTicket = await TicketAsync(_other);

        Assert.Equal("FIELD_VALUE_INVALID", await Code(await FillAsync(_member, ticket, budget, "a lot")));
        Assert.Equal("FIELD_VALUE_INVALID", await Code(await FillAsync(_member, ticket, channel, otherOptions[0].ToString())));
        Assert.Equal("VALIDATION_FAILED", await Code(await FillAsync(_member, ticket, budget, new string('1', 5000))));
        Assert.Equal("FIELD_NOT_FOUND", await Code(await FillAsync(_member, ticket, foreign, "1")));
        Assert.Equal("FIELD_NOT_FOUND", await Code(await FillAsync(_member, ticket, Guid.NewGuid(), "1")));
        Assert.Equal("TICKET_NOT_FOUND", await Code(await FillAsync(_member, otherTicket, budget, "1")));
        Assert.Equal(HttpStatusCode.NotFound, (await FillAsync(_outsider, ticket, budget, "1")).StatusCode);

        await As(_member).PostAsync($"/api/boards/{_board.Id}/tickets/{ticket}/archive", null);
        Assert.Equal("TICKET_ARCHIVED", await Code(await FillAsync(_member, ticket, budget, "1")));
        Assert.Empty(await NewContext().TicketFieldValues.ToListAsync());
    }

    [Fact]
    public async Task Renaming_keeps_the_values_and_removing_an_option_clears_only_that_one()
    {
        await SetUpAsync();
        var (id, options) = await FieldAsync("Channel", "Dropdown", null, "Mail", "Web", "Print");
        var (mail, web) = (await TicketAsync(), await TicketAsync());
        await FillAsync(_member, mail, id, options[0].ToString());
        await FillAsync(_member, web, id, options[1].ToString());

        // Print isn't mentioned (someone else may have just added it): it stays. Two options swap names in one go.
        var changed = await ChangeAsync(_admin, id, "Media", [new { id = options[0], name = "Print" }, new { id = options[2], name = "Mail" }, new { name = "Radio" }], [options[1]]);

        Assert.Equal(["Media (Dropdown): Print, Mail, Radio"], Own(await Json(changed)));
        Assert.Equal(options[0].ToString(), (await ValuesAsync(mail))[id]);
        Assert.Empty(await ValuesAsync(web));

        Assert.Equal("FIELDS_CHANGED", await Code(await ChangeAsync(_admin, id, "Media", [new { id = options[1], name = "Web" }])));
        Assert.Equal("VALIDATION_FAILED", await Code(await ChangeAsync(_admin, id, "Media", [new { name = "RADIO" }])));
        Assert.Equal("VALIDATION_FAILED", await Code(await ChangeAsync(_admin, id, "Media", [new { id = options[0], name = "" }])));
        var (text, _) = await FieldAsync("Notes");
        Assert.Equal("VALIDATION_FAILED", await Code(await ChangeAsync(_admin, text, "Notes", [new { name = "Radio" }])));
        Assert.Equal("FIELD_NAME_TAKEN", await Code(await ChangeAsync(_admin, text, "media")));
        Assert.Equal(HttpStatusCode.OK, (await ChangeAsync(_admin, text, "NOTES")).StatusCode); // its own name
        Assert.Equal(["Media (Dropdown): Print, Mail, Radio", "NOTES (Text)"], Own(await BoardAsync()));
    }

    [Fact]
    public async Task Removing_every_option_is_refused_and_nothing_changes()
    {
        await SetUpAsync();
        var (id, options) = await FieldAsync("Channel", "Dropdown", null, "Mail");
        Assert.Equal("VALIDATION_FAILED", await Code(await ChangeAsync(_admin, id, "Media", removed: options)));
        Assert.Equal(["Channel (Dropdown): Mail"], Own(await BoardAsync()));
    }

    [Fact]
    public async Task Deleting_takes_the_values_along_and_says_before_how_many()
    {
        await SetUpAsync();
        var (id, options) = await FieldAsync("Channel", "Dropdown", null, "Mail", "Web");
        var (budget, _) = await FieldAsync("Budget", "Number");
        var tickets = new[] { await TicketAsync(), await TicketAsync(), await TicketAsync() };
        await FillAsync(_member, tickets[0], id, options[0].ToString());
        await FillAsync(_member, tickets[1], id, options[0].ToString());
        await FillAsync(_member, tickets[0], budget, "5");
        await As(_member).PostAsync($"/api/boards/{_board.Id}/tickets/{tickets[1]}/archive", null); // counts too
        await As(_admin).PutAsJsonAsync($"/api/boards/{_board.Id}/fields", new { fields = new[] { new { key = id.ToString(), isHidden = true } } });

        var usage = await Json(await As(_admin).GetAsync($"/api/boards/{_board.Id}/fields/{id}/usage"));
        Assert.Equal(2, usage.GetProperty("tickets").GetInt32());
        Assert.Equal((options[0], 2), usage.GetProperty("options").EnumerateArray().Select(o => (o.GetProperty("id").GetGuid(), o.GetProperty("tickets").GetInt32())).Single());

        Assert.Equal(["Budget (Number)"], Own(await Json(await As(_admin).DeleteAsync($"/api/boards/{_board.Id}/fields/{id}"))));
        Assert.Equal(new() { [budget] = "5" }, await ValuesAsync(tickets[0]));
        Assert.Equal("FIELD_NOT_FOUND", await Code(await FillAsync(_member, tickets[2], id, options[0].ToString())));
        Assert.Equal("FIELD_NOT_FOUND", await Code(await As(_admin).DeleteAsync($"/api/boards/{_board.Id}/fields/{id}")));
        Assert.Equal(3, await NewContext().Tickets.CountAsync());
        // What happened before stays readable.
        Assert.Equal(2, await NewContext().TicketActivity.CountAsync(a => a.FieldName == "Channel"));
    }

    [Fact]
    public async Task Two_people_at_once_both_keep_their_change()
    {
        await SetUpAsync();
        var fields = new List<Guid>();
        foreach (var name in new[] { "A", "B", "C", "D" })
            fields.Add((await FieldAsync(name)).Id);
        var ticket = await TicketAsync();

        var filled = await Task.WhenAll(fields.Select((f, i) => FillAsync(i % 2 == 0 ? _admin : _member, ticket, f, $"value {i}")));

        Assert.All(filled, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        Assert.Equal(fields.Select((f, i) => (f, $"value {i}")).ToDictionary(), await ValuesAsync(ticket));

        // The same empty field at once: the last one wins, nobody gets an error.
        var (same, _) = await FieldAsync("E");
        Assert.All(await Task.WhenAll(FillAsync(_admin, ticket, same, "x"), FillAsync(_member, ticket, same, "y")), r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        Assert.Contains((await ValuesAsync(ticket))[same], new[] { "x", "y" });
    }

    [Fact]
    public async Task Filling_in_a_field_or_ticket_that_is_deleted_at_that_moment_is_a_clean_answer()
    {
        await SetUpAsync();
        var (field, _) = await FieldAsync("Budget");
        var (ticket, gone) = (await TicketAsync(), await TicketAsync());

        var noTicket = await WhileWaitingForBoardAsync(_board.Id, () => FillAsync(_member, gone, field, "x"),
            db => db.Tickets.Where(t => t.Id == gone).MarkDeletedAsync(DateTimeOffset.UtcNow, CancellationToken.None));
        var noField = await WhileWaitingForBoardAsync(_board.Id, () => FillAsync(_member, ticket, field, "x"),
            db => db.CustomFields.Where(f => f.Id == field).MarkDeletedAsync(DateTimeOffset.UtcNow, CancellationToken.None));

        Assert.Equal((HttpStatusCode.NotFound, "TICKET_NOT_FOUND"), (noTicket.StatusCode, await Code(noTicket)));
        Assert.Equal((HttpStatusCode.NotFound, "FIELD_NOT_FOUND"), (noField.StatusCode, await Code(noField)));
        // Deleted ones too: putting the field or the ticket back must not show a value that was refused.
        Assert.Empty(await NewContext().TicketFieldValues.WithDeleted().ToListAsync());
        Assert.False(await NewContext().TicketActivity.AnyAsync(a => a.Type == TicketActivityType.FieldChanged));
    }
}
