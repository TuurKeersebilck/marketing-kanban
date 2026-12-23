using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;
using MarketingKanban.Tests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;

namespace MarketingKanban.Tests.Boards;

/// <summary>Deleting an archived board for good (#172, business-rules#Boards).</summary>
[Collection(DatabaseCollection.Name)]
public class BoardDeleteTests(PostgresFixture fixture) : DatabaseTestBase(fixture)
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

    private static async Task<JsonElement> Json(HttpResponseMessage r)
    {
        var text = await r.Content.ReadAsStringAsync();
        Assert.True(r.IsSuccessStatusCode, $"{r.RequestMessage?.Method} {r.RequestMessage?.RequestUri?.AbsolutePath}: {(int)r.StatusCode} {text}");
        return JsonDocument.Parse(text).RootElement;
    }

    private static async Task<string?> Code(HttpResponseMessage r) =>
        JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.GetProperty("code").GetString();

    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3];

    private async Task AddMemberAsync(Guid board, User user, BoardRole role)
    {
        var db = NewContext();
        db.BoardMembers.Add(new BoardMember { BoardId = board, UserId = user.Id, Role = role, AddedAt = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();
    }

    /// <summary>A board with something of every kind on it, made the way people make it: through the API.</summary>
    private async Task<(Guid Board, Guid File)> FilledBoardAsync(User admin, User member, string prefix)
    {
        var client = As(admin);
        var board = (await Json(await client.PostAsJsonAsync("/api/boards", new { name = $"{prefix} board", prefix }))).GetProperty("id").GetGuid();
        await AddMemberAsync(board, member, BoardRole.Member);
        var todo = (await Json(await client.GetAsync($"/api/boards/{board}"))).GetProperty("columns").EnumerateArray()
            .First(c => c.GetProperty("name").GetString() == "To Do").GetProperty("id").GetGuid();
        var label = (await Json(await client.PostAsJsonAsync($"/api/boards/{board}/labels", new { name = "Launch", color = "Blue" }))).GetProperty("id").GetGuid();
        var ticket = (await Json(await client.PostAsJsonAsync($"/api/boards/{board}/tickets",
            new { columnId = todo, title = "Plan", assigneeIds = new[] { member.Id }, labelIds = new[] { label } }))).GetProperty("id").GetGuid();
        await Json(await As(member).PostAsJsonAsync($"/api/boards/{board}/tickets/{ticket}/comments", new { body = "<p>On it</p>" }));
        var form = new MultipartFormDataContent();
        var bytes = new ByteArrayContent(Png);
        bytes.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        form.Add(bytes, "file", "plan.png");
        var file = (await Json(await client.PostAsync($"/api/boards/{board}/tickets/{ticket}/attachments", form))).GetProperty("id").GetGuid();
        await Json(await client.PostAsJsonAsync($"/api/boards/{board}/recurring", new
        {
            title = "Weekly report", columnId = todo, priority = "Medium", frequency = "Daily", interval = 1, startDate = "2027-01-04",
            assigneeIds = new[] { member.Id }, labelIds = new[] { label },
        }));
        await Json(await client.PostAsJsonAsync($"/api/boards/{board}/invites", new { email = $"new-{prefix.ToLowerInvariant()}@example.test", role = "Member" }));
        return (board, file);
    }

    private async Task<int> RowsOfAsync(Guid board)
    {
        var db = NewContext();
        var tickets = db.Tickets.Where(t => t.BoardId == board).Select(t => t.Id);
        return await db.Boards.CountAsync(b => b.Id == board)
            + await db.Columns.CountAsync(c => c.BoardId == board)
            + await db.Labels.CountAsync(l => l.BoardId == board)
            + await db.BoardMembers.CountAsync(m => m.BoardId == board)
            + await db.InviteBoards.CountAsync(i => i.BoardId == board)
            + await db.RecurringTasks.CountAsync(r => r.BoardId == board)
            + await tickets.CountAsync()
            + await db.Comments.CountAsync(c => tickets.Contains(c.TicketId))
            + await db.Attachments.CountAsync(a => a.BoardId == board)
            + await db.TicketActivity.CountAsync(a => tickets.Contains(a.TicketId));
    }

    [Fact]
    public async Task A_workspace_admin_deletes_an_archived_board_with_everything_on_it_and_nothing_else()
    {
        var admin = await TestUsers.AddAsync(Db, "admin@example.test", WorkspaceRole.Admin);
        var member = await TestUsers.AddAsync(Db, "member@example.test");
        var (board, file) = await FilledBoardAsync(admin, member, "OLD");
        var (kept, keptFile) = await FilledBoardAsync(admin, member, "NEW");
        var keptRows = await RowsOfAsync(kept);
        Assert.True(await RowsOfAsync(board) > 10);
        await Json(await As(admin).PostAsync($"/api/boards/{board}/archive", null));

        var delete = await As(admin).DeleteAsync($"/api/boards/{board}");

        Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);
        Assert.Equal(0, await RowsOfAsync(board));
        Assert.False(File.Exists(Path.Combine(Api.AttachmentsPath, file.ToString("N"))));
        // The other board and the people are untouched.
        Assert.Equal(keptRows, await RowsOfAsync(kept));
        Assert.True(File.Exists(Path.Combine(Api.AttachmentsPath, keptFile.ToString("N"))));
        Assert.Equal(2, await NewContext().Users.CountAsync());
        Assert.Equal(HttpStatusCode.NotFound, (await As(admin).GetAsync($"/api/boards/{board}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await As(admin).DeleteAsync($"/api/boards/{board}")).StatusCode);
    }

    [Fact]
    public async Task Only_an_archived_board_and_only_by_a_workspace_admin()
    {
        var admin = await TestUsers.AddAsync(Db, "admin@example.test", WorkspaceRole.Admin);
        var lead = await TestUsers.AddAsync(Db, "lead@example.test");
        var client = As(admin);
        var board = (await Json(await client.PostAsJsonAsync("/api/boards", new { name = "Social", prefix = "SOC" }))).GetProperty("id").GetGuid();
        await AddMemberAsync(board, lead, BoardRole.Admin);

        // Not archived: the permission doesn't exist yet, so the board's own permissions don't offer it either.
        var active = await client.DeleteAsync($"/api/boards/{board}");
        Assert.Equal(HttpStatusCode.Forbidden, active.StatusCode);
        Assert.DoesNotContain("BoardDelete", (await Json(await client.GetAsync($"/api/boards/{board}"))).GetProperty("permissions").EnumerateArray().Select(p => p.GetString()));

        var archived = await Json(await client.PostAsync($"/api/boards/{board}/archive", null));
        Assert.Contains("BoardDelete", archived.GetProperty("permissions").EnumerateArray().Select(p => p.GetString()));
        // A board admin can't, not even on an archived board.
        var byLead = await As(lead).DeleteAsync($"/api/boards/{board}");
        Assert.Equal(HttpStatusCode.Forbidden, byLead.StatusCode);
        Assert.Equal("FORBIDDEN", await Code(byLead));
        Assert.Equal(1, await NewContext().Boards.CountAsync());
    }

    [Fact]
    public async Task A_restore_at_the_same_moment_wins_and_the_board_stays()
    {
        var admin = await TestUsers.AddAsync(Db, "admin@example.test", WorkspaceRole.Admin);
        var client = As(admin);
        var board = (await Json(await client.PostAsJsonAsync("/api/boards", new { name = "Social", prefix = "SOC" }))).GetProperty("id").GetGuid();
        await Json(await client.PostAsync($"/api/boards/{board}/archive", null));

        // Someone else's restore holds the board row: the delete waits for it, then finds the board restored.
        var other = NewContext();
        await using var tx = await other.Database.BeginTransactionAsync();
        await other.Boards.Where(b => b.Id == board).ExecuteUpdateAsync(u => u.SetProperty(b => b.IsArchived, false));
        var delete = client.DeleteAsync($"/api/boards/{board}");
        // Until Postgres reports the delete waiting for that lock: no fixed delay that a slow machine could outrun.
        var waits = NewContext();
        for (var i = 0; i < 200 && await waits.Database.SqlQuery<int>($"SELECT count(*)::int AS \"Value\" FROM pg_locks WHERE NOT granted").SingleAsync() == 0; i++)
            await Task.Delay(50);
        Assert.Equal(1, await waits.Database.SqlQuery<int>($"SELECT count(*)::int AS \"Value\" FROM pg_locks WHERE NOT granted").SingleAsync());
        Assert.False(delete.IsCompleted);
        await tx.CommitAsync();

        var response = await delete;
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("BOARD_NOT_ARCHIVED", await Code(response));
        Assert.Equal(1, await NewContext().Boards.CountAsync());
    }
}
