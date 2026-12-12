using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;
using MarketingKanban.Infrastructure.Text;
using MarketingKanban.Tests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MarketingKanban.Tests.Search;

/// <summary>business-rules#Search (#33).</summary>
[Collection(DatabaseCollection.Name)]
public class SearchTests(PostgresFixture fixture) : DatabaseTestBase(fixture)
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

    private static async Task<JsonElement> Json(HttpResponseMessage r) =>
        JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement;

    private User _admin = null!, _ann = null!, _bob = null!;
    private Board _soc = null!, _web = null!;

    private async Task SetUpAsync()
    {
        _admin = await TestUsers.AddAsync(NewContext(), "admin@example.test", WorkspaceRole.Admin);
        _ann = await TestUsers.AddAsync(NewContext(), "ann@example.test");
        _bob = await TestUsers.AddAsync(NewContext(), "bob@example.test");
        _soc = await BoardAsync("SOC", _ann, _bob);
        _web = await BoardAsync("WEB", _bob); // Ann isn't on it
    }

    private async Task<Board> BoardAsync(string prefix, params User[] members)
    {
        var board = new Board { Id = Guid.NewGuid(), Name = prefix == "SOC" ? "Social" : "Website", Prefix = prefix, CreatedAt = DateTimeOffset.UtcNow };
        foreach (var (name, category, position) in Column.Defaults)
            board.Columns.Add(new Column { Id = Guid.NewGuid(), Name = name, Category = category, Position = position });
        foreach (var user in members)
            board.Members.Add(new BoardMember { UserId = user.Id, Role = BoardRole.Admin, AddedAt = DateTimeOffset.UtcNow });
        var db = NewContext();
        db.Boards.Add(board);
        await db.SaveChangesAsync();
        return board;
    }

    private async Task<Guid> TicketAsync(Board board, string title, string? description = null)
    {
        var column = board.Columns.Single(c => c.Name == "To Do").Id;
        var created = await Json(await As(_admin).PostAsJsonAsync($"/api/boards/{board.Id}/tickets", new { columnId = column, title }));
        var id = created.GetProperty("id").GetGuid();
        if (description is not null)
            await As(_admin).PutAsJsonAsync($"/api/boards/{board.Id}/tickets/{id}", new
            {
                title, description, dueDate = (string?)null, version = created.GetProperty("version").GetUInt32(),
            });
        return id;
    }

    private async Task<string[]> Keys(User user, string q)
    {
        var r = await As(user).GetAsync($"/api/search?q={Uri.EscapeDataString(q)}");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return (await Json(r)).EnumerateArray().Select(e => e.GetProperty("key").GetString()!).ToArray();
    }

    [Fact]
    public async Task Finds_by_key_in_any_spelling_title_and_description_text()
    {
        await SetUpAsync();
        await TicketAsync(_soc, "Launch video");
        await TicketAsync(_soc, "Newsletter", "<p>Ask <strong>Marco</strong> for the</p><p>photos &amp; captions</p>");

        foreach (var q in new[] { "SOC-002", "soc-2", "soc2", "SOC-0002" })
            Assert.Equal(["SOC-002"], await Keys(_ann, q));
        Assert.Equal(["SOC-001"], await Keys(_ann, "LAUNCH vid"));
        Assert.Equal(["SOC-002"], await Keys(_ann, "the photos & cap")); // across blocks, entity decoded

        var hit = (await Json(await As(_ann).GetAsync("/api/search?q=marco"))).EnumerateArray().Single();
        Assert.Equal("SOC-002", hit.GetProperty("key").GetString());
        Assert.Equal("Social", hit.GetProperty("boardName").GetString());
        Assert.Equal("To Do", hit.GetProperty("columnName").GetString());
        Assert.Equal("Ask Marco for the photos & captions", hit.GetProperty("snippet").GetString());
        Assert.False(hit.TryGetProperty("descriptionText", out _));
    }

    [Fact]
    public async Task Only_boards_you_can_see()
    {
        await SetUpAsync();
        await TicketAsync(_soc, "Launch plan");
        await TicketAsync(_web, "Launch page");

        Assert.Equal(["SOC-001"], await Keys(_ann, "launch"));
        Assert.Empty(await Keys(_ann, "WEB-1"));
        Assert.Equal(2, (await Keys(_bob, "launch")).Length);
        Assert.Equal(2, (await Keys(_admin, "launch")).Length); // admins see every board
        Assert.Equal(HttpStatusCode.Unauthorized, (await Api.CreateClient().GetAsync("/api/search?q=launch")).StatusCode);
    }

    [Fact]
    public async Task Best_matches_first_and_archived_last()
    {
        await SetUpAsync();
        var archived = await TicketAsync(_soc, "Plan B");                       // SOC-001
        await TicketAsync(_soc, "Content plan");                                // SOC-002
        await TicketAsync(_soc, "Retro", "<p>The plan for next year</p>");      // SOC-003
        await TicketAsync(_soc, "Plan the shoot");                              // SOC-004
        await As(_admin).PostAsync($"/api/boards/{_soc.Id}/tickets/{archived}/archive", null);

        Assert.Equal(["SOC-004", "SOC-001", "SOC-002", "SOC-003"], await Keys(_ann, "plan"));
        var flags = (await Json(await As(_ann).GetAsync("/api/search?q=plan"))).EnumerateArray().Select(e => e.GetProperty("isArchived").GetBoolean());
        Assert.Equal([false, true, false, false], flags);
        Assert.Equal("SOC-003", (await Keys(_ann, "3"))[0]); // a bare number is a key on any board you see
    }

    [Fact]
    public async Task Wildcards_are_literal_and_tiny_or_huge_queries_find_nothing()
    {
        await SetUpAsync();
        await TicketAsync(_soc, "Budget 100% done");
        await TicketAsync(_soc, "Budget 1000 euro");
        await TicketAsync(_soc, "snake_case");

        Assert.Equal(["SOC-001"], await Keys(_ann, "100%"));
        Assert.Empty(await Keys(_ann, "t_1")); // _ isn't "any character" ("Budget 1000" has "t 1")
        Assert.Equal(["SOC-003"], await Keys(_ann, "e_ca"));
        Assert.Empty(await Keys(_ann, "b"));
        Assert.Empty(await Keys(_ann, "  "));
        Assert.Empty(await Keys(_ann, new string('a', 101)));
    }

    [Fact]
    public async Task Board_search_returns_matching_active_ids_for_members_only()
    {
        await SetUpAsync();
        var a = await TicketAsync(_soc, "Reel", "<p>with music</p>");
        var b = await TicketAsync(_soc, "Music video");
        var gone = await TicketAsync(_soc, "Old music");
        await TicketAsync(_soc, "Other");
        await TicketAsync(_web, "Music page");
        await As(_admin).PostAsync($"/api/boards/{_soc.Id}/tickets/{gone}/archive", null);

        var ids = (await Json(await As(_ann).GetAsync($"/api/boards/{_soc.Id}/tickets/search?q=music"))).EnumerateArray().Select(e => e.GetGuid());
        Assert.Equal(new[] { a, b }.Order(), ids.Order());
        Assert.NotEqual(HttpStatusCode.OK, (await As(_ann).GetAsync($"/api/boards/{_web.Id}/tickets/search?q=music")).StatusCode);
    }

    [Fact]
    public async Task Editing_the_description_updates_what_search_finds()
    {
        await SetUpAsync();
        var id = await TicketAsync(_soc, "Reel", "<p>with music</p>");
        var current = await Json(await As(_admin).GetAsync($"/api/boards/{_soc.Id}/tickets/{id}"));
        await As(_admin).PutAsJsonAsync($"/api/boards/{_soc.Id}/tickets/{id}", new
        {
            title = "Reel", description = "<p>with voice-over</p>", dueDate = (string?)null, version = current.GetProperty("version").GetUInt32(),
        });

        Assert.Empty(await Keys(_ann, "music"));
        Assert.Equal(["SOC-001"], await Keys(_ann, "voice-over"));
        Assert.Equal("with voice-over", NewContext().Tickets.AsNoTracking().Single(t => t.Id == id).DescriptionText);
    }

    [Theory]
    [InlineData("<p>Hel<strong>lo</strong> world</p>", "Hello world")]
    [InlineData("<h2>Title</h2><ul><li><p>one</p></li><li><p>two</p></li></ul>", "Title one two")]
    [InlineData("<p>a<br>b</p><hr><p>c &lt;d&gt;</p>", "a b c <d>")]
    [InlineData("<p></p>", null)]
    public void Plain_text_keeps_words_and_breaks_between_blocks(string html, string? text) =>
        Assert.Equal(text, new DescriptionSanitizer().PlainText(html));
}
