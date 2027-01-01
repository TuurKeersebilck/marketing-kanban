using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Threading.Channels;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;
using MarketingKanban.Tests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MarketingKanban.Tests.Realtime;

/// <summary>business-rules#Live updates (#35): who may listen, and what they hear.</summary>
[Collection(DatabaseCollection.Name)]
public class LiveBoardTests(PostgresFixture fixture) : DatabaseTestBase(fixture)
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
    private readonly List<HubConnection> _open = [];

    private static async Task<JsonElement> Json(HttpResponseMessage r) =>
        JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement;

    private sealed record Listener(HubConnection Connection, Channel<(string Event, JsonElement Payload)> Heard, Task Closed)
    {
        public async Task<(string Event, JsonElement Payload)> NextAsync()
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            return await Heard.Reader.ReadAsync(timeout.Token);
        }

        /// <summary>Nothing more arrives within a moment.</summary>
        public async Task<bool> QuietAsync()
        {
            using var wait = new CancellationTokenSource(TimeSpan.FromMilliseconds(700));
            try
            {
                await Heard.Reader.ReadAsync(wait.Token);
                return false;
            }
            catch (OperationCanceledException)
            {
                return true;
            }
        }
    }

    private async Task<Listener> ConnectAsync(User? user, string? origin = null, Guid? session = null)
    {
        Api.CreateClient(); // starts the test server
        var connection = new HubConnectionBuilder()
            .WithUrl(new Uri(Api.Server.BaseAddress, "api/hubs/boards"), o =>
            {
                o.HttpMessageHandlerFactory = _ => Api.Server.CreateHandler();
                o.Transports = HttpTransportType.LongPolling; // the test server has no real sockets
                o.Headers["X-Requested-With"] = "test";
                if (user is not null)
                    o.Headers[TestAuthentication.Header] = user.Id.ToString();
                if (session is not null)
                    o.Headers[TestAuthentication.SessionHeader] = session.Value.ToString();
                if (origin is not null)
                    o.Headers["Origin"] = origin;
            })
            .AddJsonProtocol(o => o.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter()))
            .Build();
        var heard = Channel.CreateUnbounded<(string, JsonElement)>();
        foreach (var name in new[] { "ticketChanged", "ticketDeleted", "boardChanged", "boardAccessLost" })
            connection.On<JsonElement>(name, payload => heard.Writer.TryWrite((name, payload)));
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        connection.Closed += _ => { closed.TrySetResult(); return Task.CompletedTask; };
        _open.Add(connection);
        await connection.StartAsync();
        return new Listener(connection, heard, closed.Task);
    }

    private User _admin = null!, _ann = null!, _bob = null!;
    private Board _board = null!;
    private Guid _todo;

    private async Task SetUpAsync()
    {
        _admin = await TestUsers.AddAsync(NewContext(), "admin@example.test", WorkspaceRole.Admin);
        _ann = await TestUsers.AddAsync(NewContext(), "ann@example.test");
        _bob = await TestUsers.AddAsync(NewContext(), "bob@example.test");
        _board = new Board { Id = Guid.NewGuid(), Name = "Social", Prefix = "SOC", CreatedAt = DateTimeOffset.UtcNow };
        foreach (var (name, category, position) in Column.Defaults)
            _board.Columns.Add(new Column { Id = Guid.NewGuid(), Name = name, Category = category, Position = position });
        _board.Members.Add(new BoardMember { UserId = _ann.Id, Role = BoardRole.Member, AddedAt = DateTimeOffset.UtcNow });
        var db = NewContext();
        db.Boards.Add(_board);
        await db.SaveChangesAsync();
        _todo = _board.Columns.Single(c => c.Name == "To Do").Id;
    }

    private async Task<JsonElement> CreateAsync(string title, string? description = null)
    {
        var t = await Json(await As(_admin).PostAsJsonAsync($"/api/boards/{_board.Id}/tickets", new { columnId = _todo, title }));
        if (description is null)
            return t;
        return await Json(await As(_admin).PutAsJsonAsync($"/api/boards/{_board.Id}/tickets/{t.GetProperty("id").GetGuid()}",
            new { title, description, dueDate = (string?)null, version = t.GetProperty("version").GetUInt32() }));
    }

    [Fact]
    public async Task Members_hear_ticket_changes_as_cards()
    {
        await SetUpAsync();
        var ann = await ConnectAsync(_ann);
        Assert.True(await ann.Connection.InvokeAsync<bool>("JoinBoard", _board.Id));

        await CreateAsync("Launch", "<p>secret plan</p>");

        var (created, card) = await ann.NextAsync();
        Assert.Equal("ticketChanged", created);
        Assert.Equal("SOC-001", card.GetProperty("key").GetString());
        var (updated, edited) = await ann.NextAsync();
        Assert.Equal("ticketChanged", updated);
        // A card, like the board list: no description or watchers over the wire.
        Assert.Equal(JsonValueKind.Null, edited.GetProperty("description").ValueKind);
        Assert.Equal(JsonValueKind.Null, edited.GetProperty("watchers").ValueKind);
        Assert.True(edited.GetProperty("version").GetUInt32() != card.GetProperty("version").GetUInt32());

        var id = card.GetProperty("id").GetGuid();
        var done = _board.Columns.Single(c => c.Category == ColumnCategory.Done).Id;
        await As(_admin).PostAsJsonAsync($"/api/boards/{_board.Id}/tickets/{id}/move", new { columnId = done });
        var (moved, movedCard) = await ann.NextAsync();
        Assert.Equal("ticketChanged", moved);
        Assert.Equal(done, movedCard.GetProperty("columnId").GetGuid());

        await As(_admin).DeleteAsync($"/api/boards/{_board.Id}/tickets/{id}");
        var (deleted, gone) = await ann.NextAsync();
        Assert.Equal("ticketDeleted", deleted);
        Assert.Equal(id, gone.GetProperty("ticketId").GetGuid());
        Assert.Equal(_admin.Id, gone.GetProperty("deletedBy").GetGuid());
    }

    [Fact]
    public async Task Comments_send_the_card_again_with_its_count()
    {
        await SetUpAsync();
        var id = (await CreateAsync("Launch")).GetProperty("id").GetGuid();
        var ann = await ConnectAsync(_ann);
        Assert.True(await ann.Connection.InvokeAsync<bool>("JoinBoard", _board.Id));

        var comment = await Json(await As(_admin).PostAsJsonAsync($"/api/boards/{_board.Id}/tickets/{id}/comments", new { body = "<p>Hi</p>" }));
        var (added, card) = await ann.NextAsync();
        Assert.Equal("ticketChanged", added);
        Assert.Equal(1, card.GetProperty("badges").GetProperty("comments").GetInt32());

        // An edit changes nothing on the card, but a board that is being searched has to ask again (#259).
        await As(_admin).PutAsJsonAsync($"/api/boards/{_board.Id}/comments/{comment.GetProperty("id").GetGuid()}", new { body = "<p>Hello</p>" });
        var (changed, same) = await ann.NextAsync();
        Assert.Equal("ticketChanged", changed);
        Assert.Equal((card.GetProperty("version").GetUInt32(), 1), (same.GetProperty("version").GetUInt32(), same.GetProperty("badges").GetProperty("comments").GetInt32()));

        await As(_admin).DeleteAsync($"/api/boards/{_board.Id}/comments/{comment.GetProperty("id").GetGuid()}");
        var (removed, after) = await ann.NextAsync();
        Assert.Equal("ticketChanged", removed);
        Assert.Equal(0, after.GetProperty("badges").GetProperty("comments").GetInt32());
    }

    [Fact]
    public async Task Non_members_cant_join_and_hear_nothing()
    {
        await SetUpAsync();
        var bob = await ConnectAsync(_bob);

        Assert.False(await bob.Connection.InvokeAsync<bool>("JoinBoard", _board.Id));
        Assert.False(await bob.Connection.InvokeAsync<bool>("JoinBoard", Guid.NewGuid())); // same answer for no board at all
        await CreateAsync("Launch");
        Assert.True(await bob.QuietAsync());

        await Assert.ThrowsAnyAsync<Exception>(() => ConnectAsync(null)); // not signed in: no connection
    }

    [Fact]
    public async Task Pages_on_other_origins_cant_connect()
    {
        await SetUpAsync();
        // Browsers send Origin on every WebSocket and cross-origin request; CORS doesn't cover WebSockets.
        await Assert.ThrowsAnyAsync<Exception>(() => ConnectAsync(_ann, "https://other.example.test"));
        await Assert.ThrowsAnyAsync<Exception>(() => ConnectAsync(_ann, "null"));

        var own = await ConnectAsync(_ann, "https://kanban.example.test");
        Assert.True(await own.Connection.InvokeAsync<bool>("JoinBoard", _board.Id));
    }

    [Fact]
    public async Task One_connection_follows_a_limited_number_of_boards()
    {
        await SetUpAsync();
        var admin = await ConnectAsync(_admin);
        var ids = new List<Guid>();
        var db = NewContext();
        for (var i = 0; i <= MarketingKanban.Api.Realtime.BoardConnections.MaxBoardsPerConnection; i++)
        {
            var b = new Board { Id = Guid.NewGuid(), Name = $"B{i}", Prefix = $"BX{(char)('A' + i / 26)}{(char)('A' + i % 26)}", CreatedAt = DateTimeOffset.UtcNow };
            db.Boards.Add(b);
            ids.Add(b.Id);
        }
        await db.SaveChangesAsync();

        foreach (var id in ids.SkipLast(1))
            Assert.True(await admin.Connection.InvokeAsync<bool>("JoinBoard", id));
        Assert.False(await admin.Connection.InvokeAsync<bool>("JoinBoard", ids[^1]));
        await admin.Connection.InvokeAsync("LeaveBoard", ids[0]);
        Assert.True(await admin.Connection.InvokeAsync<bool>("JoinBoard", ids[^1]));
    }

    [Fact]
    public async Task Removing_a_member_drops_them_from_the_board_at_once()
    {
        await SetUpAsync();
        var ann = await ConnectAsync(_ann);
        await ann.Connection.InvokeAsync<bool>("JoinBoard", _board.Id);

        Assert.True((await As(_admin).DeleteAsync($"/api/boards/{_board.Id}/members/{_ann.Id}")).IsSuccessStatusCode);

        var (lost, payload) = await ann.NextAsync();
        Assert.Equal("boardAccessLost", lost);
        Assert.Equal(_board.Id, payload.GetProperty("boardId").GetGuid());
        await CreateAsync("After she left");
        Assert.True(await ann.QuietAsync());
        Assert.False(await ann.Connection.InvokeAsync<bool>("JoinBoard", _board.Id));
    }

    [Fact]
    public async Task A_demoted_or_disabled_user_loses_boards_they_no_longer_see()
    {
        await SetUpAsync();
        var lead = await TestUsers.AddAsync(NewContext(), "lead@example.test", WorkspaceRole.Admin);
        var leadLive = await ConnectAsync(lead);
        Assert.True(await leadLive.Connection.InvokeAsync<bool>("JoinBoard", _board.Id)); // admins see every board
        var ann = await ConnectAsync(_ann);
        await ann.Connection.InvokeAsync<bool>("JoinBoard", _board.Id);

        await As(_admin).PutAsJsonAsync($"/api/users/{lead.Id}/role", new { role = "Member" });
        Assert.Equal("boardAccessLost", (await leadLive.NextAsync()).Event);
        Assert.Equal("boardChanged", (await ann.NextAsync()).Event); // one person less to assign

        await As(_admin).PostAsync($"/api/users/{_ann.Id}/disable", null);
        Assert.Equal("boardAccessLost", (await ann.NextAsync()).Event);
    }

    [Fact]
    public async Task Who_can_be_picked_follows_a_workspace_role_on_open_boards_at_once()
    {
        await SetUpAsync();
        var lead = await TestUsers.AddAsync(NewContext(), "lead@example.test", WorkspaceRole.Admin);
        var ann = await ConnectAsync(_ann);
        await ann.Connection.InvokeAsync<bool>("JoinBoard", _board.Id);

        // Without any ticket there too: they can't be picked anymore. And the other way round, they can.
        foreach (var role in new[] { "Member", "Admin" })
        {
            await As(_admin).PutAsJsonAsync($"/api/users/{lead.Id}/role", new { role });
            Assert.Equal("boardChanged", (await ann.NextAsync()).Event);
            Assert.True(await ann.QuietAsync());
        }

        foreach (var change in new[] { "disable", "enable" })
        {
            Assert.True((await As(_admin).PostAsync($"/api/users/{lead.Id}/{change}", null)).IsSuccessStatusCode);
            Assert.Equal("boardChanged", (await ann.NextAsync()).Event);
        }

        // On the board already: nothing changes there.
        await As(_admin).PutAsJsonAsync($"/api/users/{_ann.Id}/role", new { role = "Admin" });
        Assert.True(await ann.QuietAsync());

        // Someone new who accepts as a Workspace Admin can be picked on every board.
        await As(_admin).PostAsJsonAsync("/api/invites", new { email = "boss@example.test", workspaceRole = "Admin" });
        var token = Regex.Match(NewContext().EmailMessages.Single(m => m.To == "boss@example.test").TextBody, @"/invite#(\S+)").Groups[1].Value;
        Assert.True((await Api.CreateClient().PostAsJsonAsync("/api/invites/accept", new { token, displayName = "Boss", password = "a good long password" })).IsSuccessStatusCode);
        Assert.Equal("boardChanged", (await ann.NextAsync()).Event);
    }

    [Fact]
    public async Task New_members_can_be_picked_on_open_boards_at_once()
    {
        await SetUpAsync();
        var ann = await ConnectAsync(_ann);
        await ann.Connection.InvokeAsync<bool>("JoinBoard", _board.Id);

        // Someone with an account is on the board right away.
        Assert.True((await As(_admin).PostAsJsonAsync($"/api/boards/{_board.Id}/invites", new { email = _bob.Email, role = "Member" })).IsSuccessStatusCode);
        Assert.Equal("boardChanged", (await ann.NextAsync()).Event);

        // Someone new only once they accept.
        Assert.True((await As(_admin).PostAsJsonAsync($"/api/boards/{_board.Id}/invites", new { email = "new@example.test", role = "Member" })).IsSuccessStatusCode);
        Assert.True(await ann.QuietAsync());
        var mail = NewContext().EmailMessages.Single(m => m.To == "new@example.test").TextBody;
        var token = Regex.Match(mail, @"/invite#(\S+)").Groups[1].Value;
        var accepted = await Api.CreateClient().PostAsJsonAsync("/api/invites/accept", new { token, displayName = "New", password = "a good long password" });
        Assert.True(accepted.IsSuccessStatusCode, await accepted.Content.ReadAsStringAsync());
        Assert.Equal("boardChanged", (await ann.NextAsync()).Event);
    }

    [Fact]
    public async Task Column_and_label_changes_ask_for_a_reload()
    {
        await SetUpAsync();
        var ann = await ConnectAsync(_ann);
        await ann.Connection.InvokeAsync<bool>("JoinBoard", _board.Id);

        await As(_admin).PutAsJsonAsync($"/api/boards/{_board.Id}/columns/{_todo}", new { name = "Next up", category = "Unstarted" });
        Assert.Equal("boardChanged", (await ann.NextAsync()).Event);
        await As(_admin).PostAsJsonAsync($"/api/boards/{_board.Id}/labels", new { name = "Video", color = "Red" });
        Assert.Equal("boardChanged", (await ann.NextAsync()).Event);

        await ann.Connection.InvokeAsync("LeaveBoard", _board.Id);
        await CreateAsync("Nobody listening");
        Assert.True(await ann.QuietAsync());
    }

    /// <summary>A signed-in session of this user, as logging in would start it.</summary>
    private async Task<Guid> SessionAsync(User user, DateTimeOffset? lastSeen = null)
    {
        var db = NewContext();
        var at = lastSeen ?? DateTimeOffset.UtcNow;
        var session = new UserSession { Id = Guid.NewGuid(), UserId = user.Id, CreatedAt = at, LastSeenAt = at };
        db.UserSessions.Add(session);
        await db.SaveChangesAsync();
        return session.Id;
    }

    private HttpClient As(User user, Guid session)
    {
        var client = As(user);
        client.DefaultRequestHeaders.Add(TestAuthentication.SessionHeader, session.ToString());
        return client;
    }

    private static async Task<bool> ClosesAsync(Listener listener)
    {
        try
        {
            await listener.Closed.WaitAsync(TimeSpan.FromSeconds(10));
            return true;
        }
        catch (TimeoutException)
        {
            return false;
        }
    }

    [Fact]
    public async Task Logging_out_closes_the_live_connections_of_that_session_only()
    {
        await SetUpAsync();
        var laptop = await SessionAsync(_ann);
        var phone = await SessionAsync(_ann);
        var onLaptop = await ConnectAsync(_ann, session: laptop);
        var onPhone = await ConnectAsync(_ann, session: phone);
        Assert.True(await onLaptop.Connection.InvokeAsync<bool>("JoinBoard", _board.Id));
        Assert.True(await onPhone.Connection.InvokeAsync<bool>("JoinBoard", _board.Id));

        Assert.Equal(HttpStatusCode.NoContent, (await As(_ann, laptop).PostAsync("/api/auth/logout", null)).StatusCode);

        Assert.True(await ClosesAsync(onLaptop));
        await CreateAsync("Still live on the phone");
        Assert.Equal("ticketChanged", (await onPhone.NextAsync()).Event);
        Assert.Equal(HubConnectionState.Connected, onPhone.Connection.State);
    }

    [Fact]
    public async Task A_new_password_closes_every_connection_and_so_does_disabling()
    {
        await SetUpAsync();
        var here = await SessionAsync(_ann);
        var elsewhere = await SessionAsync(_ann);
        var liveHere = await ConnectAsync(_ann, session: here);
        var liveElsewhere = await ConnectAsync(_ann, session: elsewhere);
        Assert.True(await liveHere.Connection.InvokeAsync<bool>("JoinBoard", _board.Id));
        Assert.True(await liveElsewhere.Connection.InvokeAsync<bool>("JoinBoard", _board.Id));

        var change = await As(_ann, here).PostAsJsonAsync("/api/auth/change-password",
            new { currentPassword = TestUsers.Password, newPassword = "a brand new password" });
        Assert.Equal(HttpStatusCode.OK, change.StatusCode);
        Assert.True(await ClosesAsync(liveElsewhere));
        Assert.True(await ClosesAsync(liveHere)); // the page connects again, with its new session (#279)

        var again = await ConnectAsync(_ann, session: await NewContext().UserSessions.Where(s => s.UserId == _ann.Id).Select(s => s.Id).SingleAsync());
        Assert.True(await again.Connection.InvokeAsync<bool>("JoinBoard", _board.Id));
        await As(_admin).PostAsync($"/api/users/{_ann.Id}/disable", null);
        Assert.True(await ClosesAsync(again));
    }

    [Fact]
    public async Task The_sweep_closes_connections_whose_session_expired()
    {
        await SetUpAsync();
        var fresh = await ConnectAsync(_ann, session: await SessionAsync(_ann));
        var stale = await ConnectAsync(_bob, session: await SessionAsync(_bob,
            DateTimeOffset.UtcNow - MarketingKanban.Application.Auth.AuthService.SessionIdleLifetime - TimeSpan.FromMinutes(1)));
        // A call is handled only once the server has registered the connection: start can return before that.
        await fresh.Connection.InvokeAsync<bool>("JoinBoard", _board.Id);
        await stale.Connection.InvokeAsync<bool>("JoinBoard", _board.Id);

        var closed = await Api.Services.GetRequiredService<MarketingKanban.Api.Realtime.LiveSessions>()
            .CloseEndedAsync(null, CancellationToken.None);

        Assert.Equal(1, closed);
        Assert.True(await ClosesAsync(stale));
        Assert.Equal(HubConnectionState.Connected, fresh.Connection.State);
    }

    /// <summary>Connections first: the test server goes with the base.</summary>
    public override async Task DisposeAsync()
    {
        foreach (var c in _open)
            await c.DisposeAsync();
        await base.DisposeAsync();
    }
}
