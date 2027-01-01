using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;
using MarketingKanban.Tests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;

namespace MarketingKanban.Tests.Boards;

/// <summary>Saved filters (#261): one person's, on one board.</summary>
[Collection(DatabaseCollection.Name)]
public class SavedFilterTests(PostgresFixture fixture) : DatabaseTestBase(fixture)
{
    private sealed class Factory(string cs) : ApiFactory(cs)
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureServices(services => services.AddTestAuthentication());
        }
    }

    private Factory? _api;
    private Factory Api => _api ??= CreateApi(cs => new Factory(cs));
    private HttpClient As(User user) => Api.CreateClient().As(user.Id);

    private User _admin = null!, _ann = null!, _bob = null!;
    private Board _board = null!, _other = null!;

    private async Task SetUpAsync()
    {
        _admin = await TestUsers.AddAsync(NewContext(), "admin@example.test", WorkspaceRole.Admin);
        _ann = await TestUsers.AddAsync(NewContext(), "ann@example.test");
        _bob = await TestUsers.AddAsync(NewContext(), "bob@example.test");
        _board = await BoardAsync("SOC", _ann, _bob);
        _other = await BoardAsync("WEB", _ann);
    }

    private async Task<Board> BoardAsync(string prefix, params User[] members)
    {
        var board = new Board { Id = Guid.NewGuid(), Name = prefix, Prefix = prefix, CreatedAt = DateTimeOffset.UtcNow };
        foreach (var (column, category, position) in Column.Defaults)
            board.Columns.Add(new Column { Id = Guid.NewGuid(), Name = column, Category = category, Position = position });
        foreach (var user in members)
            board.Members.Add(new BoardMember { UserId = user.Id, Role = BoardRole.Member, AddedAt = DateTimeOffset.UtcNow });
        var db = NewContext();
        db.Boards.Add(board);
        await db.SaveChangesAsync();
        return board;
    }

    private string Url(Board? board = null, Guid? id = null) => $"/api/boards/{(board ?? _board).Id}/saved-filters{(id is null ? "" : $"/{id}")}";

    private static async Task<JsonElement> Json(HttpResponseMessage r, HttpStatusCode status = HttpStatusCode.OK)
    {
        var text = await r.Content.ReadAsStringAsync();
        Assert.True(r.StatusCode == status, $"{(int)r.StatusCode} {text}");
        return JsonDocument.Parse(text).RootElement;
    }

    private async Task<Guid> SaveAsync(User user, string name, string query = "assignee=me", Board? board = null) =>
        (await Json(await As(user).PostAsJsonAsync(Url(board), new { name, query }), HttpStatusCode.Created)).GetProperty("id").GetGuid();

    private async Task<string[]> ListAsync(User user, Board? board = null) =>
        (await Json(await As(user).GetAsync(Url(board)))).EnumerateArray().Select(f => $"{f.GetProperty("name")}: {f.GetProperty("query")}").ToArray();

    private static async Task Refused(string code, HttpStatusCode status, Task<HttpResponseMessage> request) =>
        Assert.Equal(code, (await Json(await request, status)).GetProperty("code").GetString());

    [Fact]
    public async Task You_save_rename_update_and_delete_your_own()
    {
        await SetUpAsync();
        var id = await SaveAsync(_ann, "  My urgent\u0000 tickets ", "assignee=me&priority=Urgent%2CHigh");
        await SaveAsync(_ann, "launch", "q=spring+launch%26more&due=week");
        Assert.Equal(["launch: q=spring+launch%26more&due=week", "My urgent tickets: assignee=me&priority=Urgent%2CHigh"], await ListAsync(_ann));

        // One at a time: the other stays.
        await Json(await As(_ann).PutAsJsonAsync(Url(id: id), new { name = "Urgent" }));
        await Json(await As(_ann).PutAsJsonAsync(Url(id: id), new { query = "priority=Urgent" }));
        await Json(await As(_ann).PutAsJsonAsync(Url(id: id), new { name = "URGENT" })); // its own name, in capitals
        Assert.Equal(["launch: q=spring+launch%26more&due=week", "URGENT: priority=Urgent"], await ListAsync(_ann));

        Assert.Equal(HttpStatusCode.NoContent, (await As(_ann).DeleteAsync(Url(id: id))).StatusCode);
        await Refused("FILTER_NOT_FOUND", HttpStatusCode.NotFound, As(_ann).DeleteAsync(Url(id: id)));
        await Refused("FILTER_NOT_FOUND", HttpStatusCode.NotFound, As(_ann).PutAsJsonAsync(Url(id: id), new { name = "Back" }));
        Assert.Single(await ListAsync(_ann));
    }

    [Fact]
    public async Task Nobody_else_sees_or_changes_them_an_admin_neither()
    {
        await SetUpAsync();
        var id = await SaveAsync(_ann, "Mine");
        await SaveAsync(_bob, "Mine", "due=overdue"); // the same name is fine for someone else
        foreach (var user in new[] { _bob, _admin })
        {
            await Refused("FILTER_NOT_FOUND", HttpStatusCode.NotFound, As(user).PutAsJsonAsync(Url(id: id), new { name = "Taken over" }));
            await Refused("FILTER_NOT_FOUND", HttpStatusCode.NotFound, As(user).DeleteAsync(Url(id: id)));
        }
        Assert.Equal(["Mine: assignee=me"], await ListAsync(_ann));
        Assert.Equal(["Mine: due=overdue"], await ListAsync(_bob));
        Assert.Empty(await ListAsync(_admin));
    }

    [Fact]
    public async Task They_belong_to_one_board_and_need_access_to_it()
    {
        await SetUpAsync();
        var id = await SaveAsync(_ann, "Here");
        await SaveAsync(_ann, "Here", board: _other);
        await Refused("FILTER_NOT_FOUND", HttpStatusCode.NotFound, As(_ann).DeleteAsync(Url(_other, id)));
        await NewContext().BoardMembers.Where(m => m.BoardId == _board.Id && m.UserId == _ann.Id).ExecuteDeleteAsync();
        foreach (var request in new[]
        {
            As(_ann).GetAsync(Url()), As(_ann).PostAsJsonAsync(Url(), new { name = "x", query = "due=week" }),
            As(_ann).PutAsJsonAsync(Url(id: id), new { name = "x" }), As(_ann).DeleteAsync(Url(id: id)),
        })
            Assert.Equal(HttpStatusCode.NotFound, (await request).StatusCode);
        Assert.Equal(["Here: assignee=me"], await ListAsync(_ann, _other));
    }

    [Fact]
    public async Task Names_are_unique_and_there_are_at_most_twenty()
    {
        await SetUpAsync();
        await SaveAsync(_ann, "Urgent");
        var id = await SaveAsync(_ann, "Launch");
        await Refused("FILTER_NAME_TAKEN", HttpStatusCode.Conflict, As(_ann).PostAsJsonAsync(Url(), new { name = " urgent ", query = "due=week" }));
        await Refused("FILTER_NAME_TAKEN", HttpStatusCode.Conflict, As(_ann).PutAsJsonAsync(Url(id: id), new { name = "URGENT" }));
        for (var i = 3; i <= SavedFilter.MaxPerBoard; i++)
            await SaveAsync(_ann, $"Filter {i}");
        await Refused("FILTER_LIMIT", HttpStatusCode.Conflict, As(_ann).PostAsJsonAsync(Url(), new { name = "One more", query = "due=week" }));
        await Json(await As(_ann).PutAsJsonAsync(Url(id: id), new { query = "due=week" })); // changing one still works
        await SaveAsync(_ann, "One more", board: _other);
        await SaveAsync(_bob, "One more");
        Assert.Equal(SavedFilter.MaxPerBoard, (await ListAsync(_ann)).Length);
    }

    [Fact]
    public async Task Only_filters_can_be_saved()
    {
        await SetUpAsync();
        foreach (var query in new[] { "view=week", "assignee", "assignee=", "due=week&due=overdue", "due=week&", "q=a b", "q=a\nb", "q=\u0000", "q=é", "board=x", "q=a=b", $"q={new string('x', SavedFilter.MaxQueryLength)}", "", null })
            await Refused("VALIDATION_FAILED", HttpStatusCode.BadRequest, As(_ann).PostAsJsonAsync(Url(), new { name = "x", query }));
        foreach (var name in new[] { "", "  ", "\u0000", new string('x', 51), null })
            await Refused("VALIDATION_FAILED", HttpStatusCode.BadRequest, As(_ann).PostAsJsonAsync(Url(), new { name, query = "due=week" }));
        Assert.Empty(await ListAsync(_ann));
        // What it says doesn't matter: a label or a person can go later as well.
        await SaveAsync(_ann, "Old", $"label={Guid.NewGuid()}%2Cx&priority=Whatever");
        await SaveAsync(_ann, "Long", $"q={new string('x', SavedFilter.MaxQueryLength - 2)}");
    }

    [Fact]
    public async Task They_go_with_the_board_and_with_the_person()
    {
        await SetUpAsync();
        await SaveAsync(_ann, "A");
        await SaveAsync(_bob, "B");
        await SaveAsync(_ann, "C", board: _other);
        await As(_admin).PostAsync($"/api/users/{_bob.Id}/disable", null);
        Assert.Equal(HttpStatusCode.NoContent, (await As(_admin).PostAsync($"/api/users/{_bob.Id}/erase", null)).StatusCode);
        Assert.Equal(["A", "C"], await NewContext().SavedFilters.Select(f => f.Name).Order().ToListAsync());

        await As(_admin).PostAsync($"/api/boards/{_board.Id}/archive", null);
        Assert.True((await As(_admin).DeleteAsync($"/api/boards/{_board.Id}")).IsSuccessStatusCode);
        Assert.Equal(["C"], await NewContext().SavedFilters.Select(f => f.Name).ToListAsync());
    }
}
