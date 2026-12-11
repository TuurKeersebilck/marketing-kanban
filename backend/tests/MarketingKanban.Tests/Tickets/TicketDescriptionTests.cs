using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;
using MarketingKanban.Tests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace MarketingKanban.Tests.Tickets;

[Collection(DatabaseCollection.Name)]
public class TicketDescriptionTests(PostgresFixture fixture) : DatabaseTestBase(fixture)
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

    private ApiFactory? _api;
    private HttpClient As(User user) => (_api ??= CreateApi(cs => new Factory(cs, _time))).CreateClient().As(user.Id);

    private static async Task<JsonElement> Json(HttpResponseMessage r) =>
        JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement;

    private User _admin = null!, _member = null!;
    private Board _board = null!;
    private Guid _ticket;

    private async Task SetUpAsync()
    {
        _admin = await TestUsers.AddAsync(NewContext(), "boardadmin@example.test");
        _member = await TestUsers.AddAsync(NewContext(), "member@example.test");
        _board = new Board { Id = Guid.NewGuid(), Name = "Social", Prefix = "SOC", CreatedAt = _time.GetUtcNow() };
        foreach (var (name, category, position) in Column.Defaults)
            _board.Columns.Add(new Column { Id = Guid.NewGuid(), Name = name, Category = category, Position = position });
        _board.Members.Add(new BoardMember { UserId = _admin.Id, Role = BoardRole.Admin, AddedAt = _time.GetUtcNow() });
        _board.Members.Add(new BoardMember { UserId = _member.Id, Role = BoardRole.Member, AddedAt = _time.GetUtcNow() });
        var db = NewContext();
        db.Boards.Add(_board);
        await db.SaveChangesAsync();

        var column = _board.Columns.Single(c => c.Name == "To Do").Id;
        var r = await As(_member).PostAsJsonAsync($"/api/boards/{_board.Id}/tickets", new { columnId = column, title = "Launch" });
        _ticket = (await Json(r)).GetProperty("id").GetGuid();
    }

    private async Task<JsonElement> Get() => await Json(await As(_member).GetAsync($"/api/boards/{_board.Id}/tickets/{_ticket}"));

    private async Task<HttpResponseMessage> Save(string description, User? by = null, string title = "Launch")
    {
        var version = (await Get()).GetProperty("version").GetUInt32();
        return await As(by ?? _member).PutAsJsonAsync($"/api/boards/{_board.Id}/tickets/{_ticket}",
            new { title, description, dueDate = (string?)null, priority = (string?)null, version });
    }

    private List<TicketActivity> DescriptionRows() =>
        NewContext().TicketActivity.Where(a => a.TicketId == _ticket && a.Type == TicketActivityType.DescriptionChanged)
            .OrderBy(a => a.CreatedAt).ToList();

    [Fact]
    public async Task The_description_is_stored_sanitized()
    {
        await SetUpAsync();

        var r = await Save("<h2>Plan</h2><p onclick=\"steal()\">Post <a href=\"javascript:steal()\">here</a><script>steal()</script></p>");

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        const string clean = "<h2>Plan</h2><p>Post <a rel=\"noopener noreferrer\" target=\"_blank\">here</a></p>";
        Assert.Equal(clean, (await Json(r)).GetProperty("description").GetString());
        Assert.Equal(clean, NewContext().Tickets.Single(t => t.Id == _ticket).Description);
        Assert.Equal(clean, (await Get()).GetProperty("description").GetString());
    }

    [Fact]
    public async Task An_empty_editor_is_no_description()
    {
        await SetUpAsync();
        await Save("<p>Text</p>");

        var r = await Save("<p></p>");

        Assert.Equal(JsonValueKind.Null, (await Json(r)).GetProperty("description").ValueKind);
        Assert.Null(NewContext().Tickets.Single(t => t.Id == _ticket).Description);
    }

    [Fact]
    public async Task An_update_without_the_description_field_is_refused_and_erases_nothing()
    {
        await SetUpAsync();
        await Save("<p>Keep me</p>");
        var version = (await Get()).GetProperty("version").GetUInt32();

        // What an app tab from before descriptions existed sends.
        var r = await As(_member).PutAsJsonAsync($"/api/boards/{_board.Id}/tickets/{_ticket}",
            new { title = "Launch", dueDate = "2027-01-01", priority = (string?)null, version });

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Equal("<p>Keep me</p>", NewContext().Tickets.Single(t => t.Id == _ticket).Description);
    }

    [Fact]
    public async Task Lists_leave_the_description_out()
    {
        await SetUpAsync();
        await Save("<p>Long text</p>");

        var list = await Json(await As(_member).GetAsync($"/api/boards/{_board.Id}/tickets"));

        Assert.Equal(JsonValueKind.Null, list[0].GetProperty("description").ValueKind);
        Assert.Equal("<p>Long text</p>", (await Get()).GetProperty("description").GetString());
    }

    [Fact]
    public async Task A_too_long_description_is_refused()
    {
        await SetUpAsync();

        var r = await Save("<p>" + new string('x', Ticket.MaxDescriptionLength) + "</p>");

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.True((await Json(r)).GetProperty("errors").TryGetProperty("description", out _));
        Assert.Null(NewContext().Tickets.Single(t => t.Id == _ticket).Description);
    }

    [Fact]
    public async Task The_same_description_after_sanitizing_changes_nothing()
    {
        await SetUpAsync();
        await Save("<p><a href=\"https://example.com\">site</a></p>");
        var before = await Get();

        // As the editor sends it back: without the attributes the server adds.
        var r = await Save("<p><a href=\"https://example.com\">site</a></p>");

        Assert.Equal(before.GetProperty("version").GetUInt32(), (await Json(r)).GetProperty("version").GetUInt32());
        Assert.Single(DescriptionRows());
    }

    [Fact]
    public async Task Autosaves_of_one_editing_spell_are_one_activity_row()
    {
        await SetUpAsync();

        await Save("<p>D</p>");
        _time.Advance(TimeSpan.FromSeconds(5));
        await Save("<p>Dr</p>");
        _time.Advance(TimeSpan.FromMinutes(9));
        await Save("<p>Draft</p>");
        var spell = Assert.Single(DescriptionRows());
        Assert.Equal(_time.GetUtcNow(), spell.CreatedAt); // moved to the last save
        Assert.Null(spell.OldValue);
        Assert.Null(spell.NewValue);

        _time.Advance(TimeSpan.FromMinutes(11)); // a new spell after a pause
        await Save("<p>Draft 2</p>");
        Assert.Equal(2, DescriptionRows().Count);

        await Save("<p>Draft 3</p>", by: _admin); // someone else
        Assert.Equal(3, DescriptionRows().Count);

        await Save("<p>Draft 3</p>", by: _admin, title: "Launch v2"); // another change in between
        await Save("<p>Draft 4</p>", by: _admin, title: "Launch v2");
        Assert.Equal(4, DescriptionRows().Count);
    }
}
