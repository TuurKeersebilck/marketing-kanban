using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;
using MarketingKanban.Tests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;

namespace MarketingKanban.Tests.Boards;

/// <summary>business-rules#Description templates: texts to start a description from (#192).</summary>
[Collection(DatabaseCollection.Name)]
public class DescriptionTemplateTests(PostgresFixture fixture) : DatabaseTestBase(fixture)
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

    private User _workspaceAdmin = null!, _admin = null!, _member = null!, _outsider = null!;
    private Board _board = null!, _other = null!;

    private async Task SetUpAsync()
    {
        _workspaceAdmin = await TestUsers.AddAsync(NewContext(), "workspace@example.test", WorkspaceRole.Admin);
        _admin = await TestUsers.AddAsync(NewContext(), "admin@example.test");
        _member = await TestUsers.AddAsync(NewContext(), "member@example.test");
        _outsider = await TestUsers.AddAsync(NewContext(), "outsider@example.test");
        _board = await AddBoardAsync("MKT");
        _other = await AddBoardAsync("HR");
    }

    private async Task<Board> AddBoardAsync(string prefix)
    {
        var board = new Board { Id = Guid.NewGuid(), Name = prefix, Prefix = prefix, CreatedAt = DateTimeOffset.UtcNow };
        board.Members.Add(new BoardMember { UserId = _admin.Id, Role = BoardRole.Admin, AddedAt = DateTimeOffset.UtcNow });
        if (prefix == "MKT")
            board.Members.Add(new BoardMember { UserId = _member.Id, Role = BoardRole.Member, AddedAt = DateTimeOffset.UtcNow });
        var db = NewContext();
        db.Boards.Add(board);
        await db.SaveChangesAsync();
        return board;
    }

    private string Url(Board? board = null, Guid? id = null) => $"/api/boards/{(board ?? _board).Id}/description-templates{(id is null ? "" : $"/{id}")}";

    private Task<HttpResponseMessage> CreateAsync(User by, string name, string? body = "<h2>Goal</h2>", Board? board = null) =>
        As(by).PostAsJsonAsync(Url(board), new { name, body });

    private async Task<Guid> IdAsync(string name) => (await Json(await CreateAsync(_admin, name))).GetProperty("id").GetGuid();

    private async Task<string[]> NamesAsync(User by) =>
        [.. (await Json(await As(by).GetAsync(Url()))).EnumerateArray().Select(t => t.GetProperty("name").GetString()!)];

    [Fact]
    public async Task Board_admins_make_them_and_everyone_on_the_board_reads_them()
    {
        await SetUpAsync();
        var created = await CreateAsync(_admin, " Newsletter ", "<h2>Goal</h2><ul data-type=\"taskList\"><li data-type=\"taskItem\" data-checked=\"false\"><p>Proofread</p></li></ul>");
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await CreateAsync(_admin, "campaign")).StatusCode);

        Assert.Equal(["campaign", "Newsletter"], await NamesAsync(_member));
        Assert.Contains("taskItem", (await Json(created)).GetProperty("body").GetString());

        var id = (await Json(created)).GetProperty("id").GetGuid();
        var updated = await As(_admin).PutAsJsonAsync(Url(id: id), new { name = "NEWSLETTER", body = "<p>Shorter</p>" }); // its own name
        Assert.Equal(("NEWSLETTER", "<p>Shorter</p>"), ((await Json(updated)).GetProperty("name").GetString(), (await Json(updated)).GetProperty("body").GetString()));
        Assert.Equal(HttpStatusCode.NoContent, (await As(_admin).DeleteAsync(Url(id: id))).StatusCode);
        Assert.Equal(["campaign"], await NamesAsync(_member));
        Assert.Equal("TEMPLATE_NOT_FOUND", await Code(await As(_admin).DeleteAsync(Url(id: id))));
    }

    [Fact]
    public async Task Members_can_not_change_them_and_another_boards_are_out_of_reach()
    {
        await SetUpAsync();
        var id = await IdAsync("Newsletter");
        foreach (var (user, status) in new[] { (_member, HttpStatusCode.Forbidden), (_outsider, HttpStatusCode.NotFound) })
        {
            Assert.Equal(status, (await CreateAsync(user, "X")).StatusCode);
            Assert.Equal(status, (await As(user).PutAsJsonAsync(Url(id: id), new { name = "X", body = "<p>x</p>" })).StatusCode);
            Assert.Equal(status, (await As(user).DeleteAsync(Url(id: id))).StatusCode);
        }
        Assert.Equal(HttpStatusCode.NotFound, (await As(_outsider).GetAsync(Url())).StatusCode);
        // An admin of both boards, through the wrong one.
        Assert.Equal("TEMPLATE_NOT_FOUND", await Code(await As(_admin).PutAsJsonAsync(Url(_other, id), new { name = "X", body = "<p>x</p>" })));
        Assert.Equal("TEMPLATE_NOT_FOUND", await Code(await As(_admin).DeleteAsync(Url(_other, id))));
        Assert.Empty((await Json(await As(_admin).GetAsync(Url(_other)))).EnumerateArray());

        await NewContext().Boards.Where(b => b.Id == _board.Id).ExecuteUpdateAsync(s => s.SetProperty(b => b.IsArchived, true));
        Assert.False((await CreateAsync(_admin, "X")).IsSuccessStatusCode);
        Assert.Equal(["Newsletter"], await NamesAsync(_member));
    }

    [Fact]
    public async Task The_text_is_cleaned_like_a_description_and_has_no_images()
    {
        await SetUpAsync();
        var image = $"/api/boards/{_board.Id}/attachments/{Guid.NewGuid()}";
        var body = (await Json(await CreateAsync(_admin, "X",
            $"<h2 onclick=\"x()\">Goal</h2><script>alert(1)</script><p><a href=\"javascript:alert(1)\">bad</a> <a href=\"https://example.test\">good</a></p><img src=\"{image}\"><img src=\"https://example.test/a.png\">")))
            .GetProperty("body").GetString()!;
        Assert.Contains("<h2>Goal</h2>", body);
        Assert.Contains("https://example.test\"", body);
        foreach (var gone in new[] { "script", "onclick", "<img", "alert" })
            Assert.DoesNotContain(gone, body);
        // Only an image leaves nothing.
        Assert.Equal(HttpStatusCode.BadRequest, (await CreateAsync(_admin, "Y", $"<img src=\"{image}\">")).StatusCode);
    }

    [Fact]
    public async Task Names_and_texts_are_checked()
    {
        await SetUpAsync();
        await IdAsync("Newsletter");
        Assert.Equal("TEMPLATE_NAME_TAKEN", await Code(await CreateAsync(_admin, "newsletter")));
        Assert.Equal(HttpStatusCode.Created, (await CreateAsync(_admin, "newsletter", board: _other)).StatusCode);

        async Task<bool> Refused(string field, string name, string? body) =>
            (await Json(await CreateAsync(_admin, name, body))).GetProperty("errors").TryGetProperty(field, out _);
        Assert.True(await Refused("name", " ", "<p>x</p>"));
        Assert.True(await Refused("name", "\0", "<p>x</p>"));
        Assert.True(await Refused("name", new string('a', 51), "<p>x</p>"));
        Assert.True(await Refused("body", "X", null));
        Assert.True(await Refused("body", "X", "<p> </p>"));
        Assert.True(await Refused("body", "X", $"<p>{new string('a', Ticket.MaxDescriptionLength)}</p>"));
        Assert.Equal(["Newsletter"], await NamesAsync(_admin));
    }

    [Fact]
    public async Task A_board_has_at_most_20_also_when_two_are_added_at_once()
    {
        await SetUpAsync();
        var db = NewContext();
        for (var i = 0; i < DescriptionTemplate.MaxPerBoard - 1; i++)
            db.DescriptionTemplates.Add(new DescriptionTemplate { Id = Guid.NewGuid(), BoardId = _board.Id, Name = $"T{i}", NormalizedName = $"T{i}", Body = "<p>x</p>", CreatedAt = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();

        var both = await Task.WhenAll(CreateAsync(_admin, "One"), CreateAsync(_admin, "Two"));

        Assert.Equal([HttpStatusCode.Created, HttpStatusCode.Conflict], both.Select(r => r.StatusCode).Order());
        Assert.Equal("TEMPLATE_LIMIT", await Code(both.Single(r => !r.IsSuccessStatusCode)));
    }

    [Fact]
    public async Task They_go_with_the_board_and_one_changed_and_deleted_at_once_gives_a_clean_answer()
    {
        await SetUpAsync();
        for (var i = 0; i < 5; i++)
        {
            var id = await IdAsync($"T{i}");
            var update = As(_admin).PutAsJsonAsync(Url(id: id), new { name = $"U{i}", body = "<p>x</p>" });
            Assert.Equal(HttpStatusCode.NoContent, (await As(_admin).DeleteAsync(Url(id: id))).StatusCode);
            Assert.Contains((await update).StatusCode, new[] { HttpStatusCode.OK, HttpStatusCode.NotFound });
        }
        await IdAsync("Stays until the board goes");
        await As(_workspaceAdmin).PostAsync($"/api/boards/{_board.Id}/archive", null);
        Assert.True((await As(_workspaceAdmin).DeleteAsync($"/api/boards/{_board.Id}")).IsSuccessStatusCode);
        Assert.Empty(await NewContext().DescriptionTemplates.ToListAsync());
    }
}
