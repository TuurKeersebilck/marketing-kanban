using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using MarketingKanban.Application.Realtime;
using MarketingKanban.Application.Tickets;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;
using MarketingKanban.Tests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace MarketingKanban.Tests.Tickets;

/// <summary>business-rules#Tickets: what a card shows without opening the ticket (#88).</summary>
[Collection(DatabaseCollection.Name)]
public class TicketBadgesTests(PostgresFixture fixture) : DatabaseTestBase(fixture)
{
    /// <summary>Live updates that fail once <see cref="Broken"/> is set.</summary>
    private sealed class FlakyEvents : IBoardEvents
    {
        public bool Broken { get; set; }
        private Task Send() => Broken ? throw new InvalidOperationException("hub down") : Task.CompletedTask;
        public Task TicketChangedAsync(TicketDto card, CancellationToken ct = default) => Send();
        public Task TicketDeletedAsync(Guid boardId, Guid ticketId, Guid deletedBy, CancellationToken ct = default) => Send();
        public Task BoardChangedAsync(Guid boardId, CancellationToken ct = default) => Send();
        public Task AccessChangedAsync(Guid userId, CancellationToken ct = default) => Send();
        public Task SessionsEndedAsync(Guid userId, CancellationToken ct = default) => Task.CompletedTask;
    }

    private readonly FlakyEvents _events = new();

    private sealed class Factory(string cs, FlakyEvents events) : ApiFactory(cs)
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

    private Factory? _api;
    private HttpClient Client => (_api ??= CreateApi(cs => new Factory(cs, _events))).CreateClient().As(_ann.Id);

    private static async Task<JsonElement> Json(HttpResponseMessage r) =>
        JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement;

    private User _ann = null!;
    private Board _board = null!;

    private async Task SetUpAsync()
    {
        _ann = await TestUsers.AddAsync(NewContext(), "ann@example.test");
        _board = new Board { Id = Guid.NewGuid(), Name = "Social", Prefix = "SOC", CreatedAt = DateTimeOffset.UtcNow };
        foreach (var (name, category, position) in Column.Defaults)
            _board.Columns.Add(new Column { Id = Guid.NewGuid(), Name = name, Category = category, Position = position });
        _board.Members.Add(new BoardMember { UserId = _ann.Id, Role = BoardRole.Admin, AddedAt = DateTimeOffset.UtcNow });
        var db = NewContext();
        db.Boards.Add(_board);
        await db.SaveChangesAsync();
    }

    private string Tickets => $"/api/boards/{_board.Id}/tickets";

    private async Task<JsonElement> CreateAsync(string title)
    {
        var column = _board.Columns.Single(c => c.Name == "To Do").Id;
        return await Json(await Client.PostAsJsonAsync(Tickets, new { columnId = column, title }));
    }

    private async Task<JsonElement> DescribeAsync(JsonElement ticket, string description) =>
        await Json(await Client.PutAsJsonAsync($"{Tickets}/{ticket.GetProperty("id").GetGuid()}", new
        {
            title = ticket.GetProperty("title").GetString(), description, dueDate = (string?)null,
            version = ticket.GetProperty("version").GetUInt32(),
        }));

    private async Task<HttpResponseMessage> UploadAsync(Guid ticket, bool inline)
    {
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3]);
        file.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        form.Add(file, "file", "shot.png");
        if (inline)
            form.Add(new StringContent("true"), "inline");
        return await Client.PostAsync($"{Tickets}/{ticket}/attachments", form);
    }

    private async Task<JsonElement> BadgesAsync(string title) =>
        (await Json(await Client.GetAsync(Tickets))).EnumerateArray()
            .Single(t => t.GetProperty("title").GetString() == title).GetProperty("badges");

    private static void AssertBadges(JsonElement b, bool description, int done, int total, int comments, int attachments)
    {
        Assert.Equal(description, b.GetProperty("hasDescription").GetBoolean());
        Assert.Equal((done, total), (b.GetProperty("checklistDone").GetInt32(), b.GetProperty("checklistTotal").GetInt32()));
        Assert.Equal(comments, b.GetProperty("comments").GetInt32());
        Assert.Equal(attachments, b.GetProperty("attachments").GetInt32());
    }

    [Fact]
    public async Task A_new_ticket_has_nothing_to_show()
    {
        await SetUpAsync();
        await CreateAsync("Empty");
        AssertBadges(await BadgesAsync("Empty"), false, 0, 0, 0, 0);
    }

    [Fact]
    public async Task Description_checklist_comments_and_files_are_counted()
    {
        await SetUpAsync();
        var ticket = await CreateAsync("Teaser");
        var id = ticket.GetProperty("id").GetGuid();
        await DescribeAsync(ticket, """
            <p>Goal</p><ul data-type="taskList"><li data-checked="true" data-type="taskItem"><p>Cut</p></li><li data-checked="false" data-type="taskItem"><p>Music</p></li><li data-checked="false" data-type="taskItem"><p>Subtitles</p></li></ul>
            """);
        await Client.PostAsJsonAsync($"{Tickets}/{id}/comments", new { body = "<p>First</p>" });
        var second = await Json(await Client.PostAsJsonAsync($"{Tickets}/{id}/comments", new { body = "<p>Second</p>" }));
        await UploadAsync(id, inline: false);
        await UploadAsync(id, inline: true); // an image in the description: not in the file list, not counted

        AssertBadges(await BadgesAsync("Teaser"), true, 1, 3, 2, 1);
        // The ticket itself (the panel) carries the same.
        AssertBadges((await Json(await Client.GetAsync($"{Tickets}/{id}"))).GetProperty("badges"), true, 1, 3, 2, 1);

        await Client.DeleteAsync($"/api/boards/{_board.Id}/comments/{second.GetProperty("id").GetGuid()}");
        // A file upload touches the ticket (new version): clear the description from a fresh read.
        await DescribeAsync(await Json(await Client.GetAsync($"{Tickets}/{id}")), "");
        AssertBadges(await BadgesAsync("Teaser"), false, 0, 0, 1, 1);
    }

    [Fact]
    public async Task A_failing_live_update_doesnt_fail_a_saved_comment_or_file()
    {
        await SetUpAsync();
        var id = (await CreateAsync("Teaser")).GetProperty("id").GetGuid();
        _events.Broken = true;

        // Saved, so the answer must say so: an error here would invite a retry and a duplicate comment.
        Assert.Equal(System.Net.HttpStatusCode.Created,
            (await Client.PostAsJsonAsync($"{Tickets}/{id}/comments", new { body = "<p>Once</p>" })).StatusCode);
        Assert.True((await UploadAsync(id, inline: false)).IsSuccessStatusCode);

        _events.Broken = false;
        AssertBadges(await BadgesAsync("Teaser"), false, 0, 0, 1, 1);
    }
}
