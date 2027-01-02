using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MarketingKanban.Application.Auth;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;
using MarketingKanban.Tests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace MarketingKanban.Tests.Mcp;

/// <summary>AI assistants (#156): connecting over OAuth, what a token may do, and the tools, through the official MCP client.</summary>
[Collection(DatabaseCollection.Name)]
public class McpTests(PostgresFixture fixture) : DatabaseTestBase(fixture)
{
    private sealed class Factory(string cs) : ApiFactory(cs)
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureServices(services => services.AddTestAuthentication());
        }
    }

    private const string Callback = "https://assistant.example.test/callback";
    private const string Resource = "https://kanban.example.test/api/mcp";
    private static readonly string Verifier = new('v', 43);
    private static readonly string Challenge = WebEncoders.Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(Verifier)));

    private Factory? _api;
    private Factory Api => _api ??= CreateApi(cs => new Factory(cs));
    private HttpClient As(User user) => Api.CreateClient().As(user.Id);

    /// <summary>An assistant: no cookie and no X-Requested-With.</summary>
    private HttpClient Assistant()
    {
        var client = Api.CreateClient();
        client.DefaultRequestHeaders.Clear();
        return client;
    }

    private User _admin = null!, _ann = null!, _bob = null!;
    private Board _soc = null!, _web = null!;

    private async Task SetUpAsync(bool enabled = true)
    {
        _admin = await TestUsers.AddAsync(NewContext(), "admin@example.test", WorkspaceRole.Admin);
        _ann = await TestUsers.AddAsync(NewContext(), "ann@example.test");
        _bob = await TestUsers.AddAsync(NewContext(), "bob@example.test");
        _soc = await BoardAsync("SOC", "Social", _ann, _bob);
        _web = await BoardAsync("WEB", "Website", _bob); // Ann isn't on it
        if (enabled)
            (await As(_admin).PutAsJsonAsync("/api/settings/mcp", new { enabled = true })).EnsureSuccessStatusCode();
    }

    private async Task<Board> BoardAsync(string prefix, string name, params User[] members)
    {
        var board = new Board { Id = Guid.NewGuid(), Name = name, Prefix = prefix, CreatedAt = DateTimeOffset.UtcNow };
        foreach (var (column, category, position) in Column.Defaults)
            board.Columns.Add(new Column { Id = Guid.NewGuid(), Name = column, Category = category, Position = position });
        foreach (var user in members)
            board.Members.Add(new BoardMember { UserId = user.Id, Role = BoardRole.Member, AddedAt = DateTimeOffset.UtcNow });
        var db = NewContext();
        db.Boards.Add(board);
        await db.SaveChangesAsync();
        return board;
    }

    private async Task TicketAsync(Board board, string title) =>
        (await As(_admin).PostAsJsonAsync($"/api/boards/{board.Id}/tickets",
            new { columnId = board.Columns.Single(c => c.Name == "To Do").Id, title })).EnsureSuccessStatusCode();

    private static async Task<JsonElement> Json(HttpResponseMessage r) => JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement;

    private async Task<string> RegisterAsync(string redirect = Callback) =>
        (await Json(await Assistant().PostAsJsonAsync("/api/oauth/register", new { client_name = "Claude", redirect_uris = new[] { redirect } })))
        .GetProperty("client_id").GetString()!;

    private static Dictionary<string, object?> Decision(string clientId, string redirect = Callback) => new()
    {
        ["responseType"] = "code", ["clientId"] = clientId, ["redirectUri"] = redirect, ["codeChallenge"] = Challenge,
        ["codeChallengeMethod"] = "S256", ["state"] = "a b&c", ["resource"] = Resource, ["approve"] = true, ["canWrite"] = true,
    };

    private Task<HttpResponseMessage> ApproveAsync(User user, Guid? session, Dictionary<string, object?> decision)
    {
        var client = As(user);
        if (session is { } id)
            client.DefaultRequestHeaders.Add(TestAuthentication.SessionHeader, id.ToString());
        return client.PostAsJsonAsync("/api/oauth/authorize", decision);
    }

    /// <summary>Someone with a copy of the session connects an assistant while the owner chooses a new password (#277).</summary>
    [Fact]
    public async Task An_assistant_approved_during_a_password_change_does_not_outlive_it()
    {
        await SetUpAsync();
        var (session, client) = (await TestUsers.AddSessionAsync(NewContext(), _ann), await RegisterAsync());
        var change = NewContext();
        await using (var tx = await change.Database.BeginTransactionAsync())
        {
            await change.UserSessions.Where(s => s.UserId == _ann.Id).ExecuteDeleteAsync();
            await change.McpConnections.Where(c => c.UserId == _ann.Id).ExecuteDeleteAsync();
            var approving = ApproveAsync(_ann, session, Decision(client));
            await WaitingForLockAsync();
            await tx.CommitAsync();
            Assert.Equal(HttpStatusCode.Unauthorized, (await approving).StatusCode);
        }
        Assert.Equal(HttpStatusCode.Unauthorized, (await ApproveAsync(_ann, null, Decision(client))).StatusCode);
        Assert.Equal(0, await NewContext().McpConnections.CountAsync());
    }

    private async Task<Dictionary<string, Microsoft.Extensions.Primitives.StringValues>> DecideAsync(User user, Dictionary<string, object?> decision)
    {
        var response = await ApproveAsync(user, await TestUsers.AddSessionAsync(NewContext(), user), decision);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return QueryHelpers.ParseQuery(new Uri((await Json(response)).GetProperty("redirectTo").GetString()!).Query);
    }

    private Task<HttpResponseMessage> TokenAsync(params (string Key, string Value)[] form) =>
        Assistant().PostAsync("/api/oauth/token", new FormUrlEncodedContent(form.Select(f => KeyValuePair.Create(f.Key, f.Value))));

    private Task<HttpResponseMessage> ExchangeAsync(string clientId, string code, string? verifier = null, string redirect = Callback) => TokenAsync(
        ("grant_type", "authorization_code"), ("client_id", clientId), ("code", code), ("redirect_uri", redirect),
        ("code_verifier", verifier ?? Verifier), ("resource", Resource));

    private Task<HttpResponseMessage> RefreshAsync(string clientId, string token) =>
        TokenAsync(("grant_type", "refresh_token"), ("client_id", clientId), ("refresh_token", token));

    private sealed record Connected(string ClientId, string Access, string Refresh);

    private async Task<Connected> ConnectAsync(User user, bool canWrite = true)
    {
        var clientId = await RegisterAsync();
        var decision = Decision(clientId);
        decision["canWrite"] = canWrite;
        var response = await ExchangeAsync(clientId, (await DecideAsync(user, decision))["code"]!);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var tokens = await Json(response);
        return new Connected(clientId, tokens.GetProperty("access_token").GetString()!, tokens.GetProperty("refresh_token").GetString()!);
    }

    private async Task<HttpStatusCode> StatusOfAsync(string? token, Action<HttpRequestMessage>? change = null, HttpClient? client = null) =>
        (await PingAsync(token, change, client)).StatusCode;

    private async Task<HttpResponseMessage> PingAsync(string? token, Action<HttpRequestMessage>? change = null, HttpClient? client = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/mcp")
        {
            Content = JsonContent.Create(new { jsonrpc = "2.0", id = 1, method = "tools/list", @params = new { } }),
        };
        request.Headers.Accept.ParseAdd("application/json, text/event-stream");
        if (token is not null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        change?.Invoke(request);
        return await (client ?? Assistant()).SendAsync(request);
    }

    private async Task<McpClient> OpenAsync(string token)
    {
        var http = Assistant();
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await McpClient.CreateAsync(new HttpClientTransport(
            new HttpClientTransportOptions { Endpoint = new Uri(http.BaseAddress!, "/api/mcp"), TransportMode = HttpTransportMode.StreamableHttp }, http, ownsHttpClient: true));
    }

    private static string TextOf(CallToolResult result) => string.Concat(result.Content.OfType<TextContentBlock>().Select(t => t.Text));

    private static async Task<JsonElement> OkAsync(McpClient client, string tool, object? args = null)
    {
        var result = await CallAsync(client, tool, args);
        Assert.True(result.IsError != true, TextOf(result));
        return JsonDocument.Parse(TextOf(result)).RootElement;
    }

    private static async Task<string> ErrorAsync(McpClient client, string tool, object? args = null)
    {
        var result = await CallAsync(client, tool, args);
        Assert.True(result.IsError, TextOf(result));
        return TextOf(result);
    }

    private static async Task<CallToolResult> CallAsync(McpClient client, string tool, object? args) =>
        await client.CallToolAsync(tool, args as IReadOnlyDictionary<string, object?>
            ?? (args?.GetType().GetProperties() ?? []).ToDictionary(p => p.Name.TrimStart('@'), p => p.GetValue(args)));

    // ---- The switch ----

    [Fact]
    public async Task Off_by_default_everything_answers_404_and_nothing_can_be_connected()
    {
        await SetUpAsync(enabled: false);

        foreach (var path in new[] { "/.well-known/oauth-protected-resource/api/mcp", "/.well-known/oauth-authorization-server", "/api/oauth/authorize" })
            Assert.Equal(HttpStatusCode.NotFound, (await As(_ann).GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Assistant().PostAsJsonAsync("/api/oauth/register", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, await StatusOfAsync(null));
        Assert.False((await Json(await As(_ann).GetAsync("/api/me/mcp"))).GetProperty("enabled").GetBoolean());
    }

    [Fact]
    public async Task Only_a_workspace_admin_flips_the_switch_and_off_stops_a_working_token()
    {
        await SetUpAsync();
        var token = (await ConnectAsync(_ann)).Access;
        Assert.Equal(HttpStatusCode.OK, await StatusOfAsync(token));

        Assert.Equal(HttpStatusCode.Forbidden, (await As(_ann).PutAsJsonAsync("/api/settings/mcp", new { enabled = false })).StatusCode);
        await As(_admin).PutAsJsonAsync("/api/settings/mcp", new { enabled = false });
        Assert.Equal(HttpStatusCode.NotFound, await StatusOfAsync(token));

        await As(_admin).PutAsJsonAsync("/api/settings/mcp", new { enabled = true });
        Assert.Equal(HttpStatusCode.OK, await StatusOfAsync(token));
    }

    // ---- Connecting ----

    [Fact]
    public async Task A_request_without_a_token_says_where_to_sign_in_and_the_metadata_fits_together()
    {
        await SetUpAsync();

        var response = await PingAsync(null);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("Bearer resource_metadata=\"https://kanban.example.test/.well-known/oauth-protected-resource/api/mcp\"", response.Headers.WwwAuthenticate.ToString());

        var resource = await Json(await Assistant().GetAsync("/.well-known/oauth-protected-resource/api/mcp"));
        Assert.Equal(Resource, resource.GetProperty("resource").GetString());
        Assert.Equal("https://kanban.example.test", resource.GetProperty("authorization_servers")[0].GetString());
        var server = await Json(await Assistant().GetAsync("/.well-known/oauth-authorization-server"));
        Assert.Equal("https://kanban.example.test", server.GetProperty("issuer").GetString());
        Assert.Equal("https://kanban.example.test/connect", server.GetProperty("authorization_endpoint").GetString());
        Assert.Equal("S256", server.GetProperty("code_challenge_methods_supported")[0].GetString());
    }

    [Fact]
    public async Task Approving_sends_back_a_code_with_the_state_and_only_hashes_are_stored()
    {
        await SetUpAsync();
        var clientId = await RegisterAsync();

        var consent = await Json(await As(_ann).GetAsync(QueryHelpers.AddQueryString("/api/oauth/authorize",
            Decision(clientId).Where(d => d.Value is string).ToDictionary(d => d.Key, d => (string?)d.Value))));
        Assert.Equal("Claude", consent.GetProperty("clientName").GetString());
        Assert.Equal("assistant.example.test", consent.GetProperty("redirectHost").GetString());

        var answer = await DecideAsync(_ann, Decision(clientId));
        Assert.Equal("a b&c", answer["state"]);
        Assert.Equal("https://kanban.example.test", answer["iss"]);
        var tokens = await Json(await ExchangeAsync(clientId, answer["code"]!));

        var row = await NewContext().McpConnections.SingleAsync();
        Assert.Equal(_ann.Id, row.UserId);
        Assert.Equal(SecureTokens.Hash(tokens.GetProperty("access_token").GetString()!), row.AccessTokenHash);
        Assert.Equal(SecureTokens.Hash(tokens.GetProperty("refresh_token").GetString()!), row.RefreshTokenHash);
        Assert.Null(row.CodeHash);
    }

    [Fact]
    public async Task Refusing_gives_no_code_and_leaves_nothing_behind()
    {
        await SetUpAsync();
        var decision = Decision(await RegisterAsync());
        decision["approve"] = false;

        var answer = await DecideAsync(_ann, decision);

        Assert.Equal("access_denied", answer["error"]);
        Assert.False(answer.ContainsKey("code"));
        Assert.Empty(await NewContext().McpConnections.ToListAsync());
    }

    [Theory]
    [InlineData("redirectUri", "https://evil.example.test/callback")]
    [InlineData("redirectUri", "https://assistant.example.test/callback/../other")]
    [InlineData("redirectUri", null)]
    [InlineData("clientId", "made-up")]
    [InlineData("codeChallengeMethod", "plain")]
    [InlineData("codeChallenge", null)]
    [InlineData("responseType", "token")]
    [InlineData("resource", "https://other.example.test/api/mcp")]
    public async Task A_bad_connect_request_is_refused_before_anything_is_sent_anywhere(string field, string? value)
    {
        await SetUpAsync();
        var decision = Decision(await RegisterAsync());
        decision[field] = value;

        var response = await As(_ann).PostAsJsonAsync("/api/oauth/authorize", decision);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("CONNECT_REQUEST_INVALID", (await Json(response)).GetProperty("code").GetString());
        Assert.Empty(await NewContext().McpConnections.ToListAsync());
    }

    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("http://assistant.example.test/callback")]
    [InlineData("cursor://callback")]
    [InlineData("https://user@assistant.example.test/")]
    [InlineData("https://assistant.example.test/#x")]
    [InlineData("http://localhost.evil.test/")]
    public async Task Only_https_and_this_computer_can_be_registered(string redirect)
    {
        await SetUpAsync();

        var response = await Assistant().PostAsJsonAsync("/api/oauth/register", new { client_name = "X", redirect_uris = new[] { redirect } });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("invalid_redirect_uri", (await Json(response)).GetProperty("error").GetString());
    }

    [Fact]
    public async Task A_program_on_your_own_computer_may_use_another_port_but_not_another_path()
    {
        await SetUpAsync();
        var clientId = await RegisterAsync("http://localhost/callback");

        Assert.True((await DecideAsync(_ann, Decision(clientId, "http://localhost:43117/callback"))).ContainsKey("code"));
        Assert.Equal(HttpStatusCode.BadRequest,
            (await As(_ann).PostAsJsonAsync("/api/oauth/authorize", Decision(clientId, "http://localhost:43117/other"))).StatusCode);
    }

    [Fact]
    public async Task Approving_needs_a_session_and_the_apps_own_header()
    {
        await SetUpAsync();
        var decision = Decision(await RegisterAsync());

        Assert.Equal(HttpStatusCode.Unauthorized, (await Api.CreateClient().PostAsJsonAsync("/api/oauth/authorize", decision)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Assistant().As(_ann.Id).PostAsJsonAsync("/api/oauth/authorize", decision)).StatusCode);
    }

    [Fact]
    public async Task A_code_works_once_and_only_for_its_client_verifier_and_address()
    {
        await SetUpAsync();
        var clientId = await RegisterAsync();
        string code = (await DecideAsync(_ann, Decision(clientId)))["code"]!;

        Assert.Equal(HttpStatusCode.BadRequest, (await ExchangeAsync(clientId, code, verifier: new string('x', 43))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await ExchangeAsync(await RegisterAsync(), code)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await ExchangeAsync(clientId, code, redirect: "https://evil.example.test/")).StatusCode);

        // Two at the same moment: one wins.
        var both = await Task.WhenAll(ExchangeAsync(clientId, code), ExchangeAsync(clientId, code));
        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.BadRequest], both.Select(r => r.StatusCode).Order());
        Assert.Equal("invalid_grant", (await Json(await ExchangeAsync(clientId, code))).GetProperty("error").GetString());
    }

    [Fact]
    public async Task An_expired_code_is_refused()
    {
        await SetUpAsync();
        var clientId = await RegisterAsync();
        string code = (await DecideAsync(_ann, Decision(clientId)))["code"]!;
        await Db.McpConnections.ExecuteUpdateAsync(s => s.SetProperty(c => c.CodeExpiresAt, DateTimeOffset.UtcNow.AddSeconds(-1)));

        Assert.Equal(HttpStatusCode.BadRequest, (await ExchangeAsync(clientId, code)).StatusCode);
    }

    [Fact]
    public async Task Refreshing_replaces_both_tokens()
    {
        await SetUpAsync();
        var first = await ConnectAsync(_ann);

        var second = await Json(await RefreshAsync(first.ClientId, first.Refresh));

        Assert.Equal(HttpStatusCode.Unauthorized, await StatusOfAsync(first.Access));
        Assert.Equal(HttpStatusCode.OK, await StatusOfAsync(second.GetProperty("access_token").GetString()));
        // At once again: refused, but the connection lives (a client refreshing twice at the same moment).
        Assert.Equal(HttpStatusCode.BadRequest, (await RefreshAsync(first.ClientId, first.Refresh)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, await StatusOfAsync(second.GetProperty("access_token").GetString()));
    }

    [Fact]
    public async Task A_replaced_refresh_token_used_later_ends_the_connection()
    {
        await SetUpAsync();
        var first = await ConnectAsync(_ann);
        var second = await Json(await RefreshAsync(first.ClientId, first.Refresh));
        await Db.McpConnections.ExecuteUpdateAsync(s => s.SetProperty(c => c.RefreshedAt, DateTimeOffset.UtcNow.AddMinutes(-5)));

        Assert.Equal(HttpStatusCode.BadRequest, (await RefreshAsync(first.ClientId, first.Refresh)).StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, await StatusOfAsync(second.GetProperty("access_token").GetString()));
        Assert.Empty(await NewContext().McpConnections.ToListAsync());
    }

    [Fact]
    public async Task A_refresh_token_needs_its_own_client_and_expires()
    {
        await SetUpAsync();
        var c = await ConnectAsync(_ann);

        Assert.Equal(HttpStatusCode.BadRequest, (await RefreshAsync(await RegisterAsync(), c.Refresh)).StatusCode);
        await Db.McpConnections.ExecuteUpdateAsync(s => s.SetProperty(x => x.RefreshExpiresAt, DateTimeOffset.UtcNow.AddSeconds(-1)));
        Assert.Equal(HttpStatusCode.BadRequest, (await RefreshAsync(c.ClientId, c.Refresh)).StatusCode);
    }

    // ---- What a token is good for ----

    [Fact]
    public async Task Unknown_and_expired_tokens_and_the_wrong_kind_of_sign_in_are_401()
    {
        await SetUpAsync();
        var c = await ConnectAsync(_ann);

        Assert.Equal(HttpStatusCode.Unauthorized, await StatusOfAsync("made-up"));
        Assert.Equal(HttpStatusCode.Unauthorized, await StatusOfAsync(c.Refresh));
        // Signed in to the app itself, without a token.
        Assert.Equal(HttpStatusCode.Unauthorized, await StatusOfAsync(null, client: As(_ann)));
        await Db.McpConnections.ExecuteUpdateAsync(s => s.SetProperty(x => x.AccessExpiresAt, DateTimeOffset.UtcNow.AddSeconds(-1)));
        Assert.Equal(HttpStatusCode.Unauthorized, await StatusOfAsync(c.Access));
    }

    [Fact]
    public async Task The_real_session_cookie_does_not_open_the_endpoint_and_a_token_does_not_open_the_api()
    {
        await SetUpAsync();
        var token = (await ConnectAsync(_ann)).Access;
        // Without test sign-in, so the cookie is really read.
        var browser = CreateApi().CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        (await browser.PostAsJsonAsync("/api/auth/login", new { email = "ann@example.test", password = TestUsers.Password })).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/api/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, await StatusOfAsync(null, client: browser));

        var other = CreateApi().CreateClient();
        other.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        Assert.Equal(HttpStatusCode.OK, await StatusOfAsync(token, client: other));
        Assert.Equal(HttpStatusCode.Unauthorized, (await other.GetAsync("/api/boards")).StatusCode);
    }

    [Fact]
    public async Task Another_website_is_refused_even_with_a_token()
    {
        await SetUpAsync();
        var token = (await ConnectAsync(_ann)).Access;

        Assert.Equal(HttpStatusCode.Forbidden, await StatusOfAsync(token, r => r.Headers.Add("Origin", "https://evil.example.test")));
    }

    [Fact]
    public async Task Disabling_the_user_and_a_new_password_end_their_connections()
    {
        await SetUpAsync();
        var ann = (await ConnectAsync(_ann)).Access;
        var bob = await ConnectAsync(_bob);
        await ConnectAsync(_bob); // a second assistant

        await As(_admin).PostAsync($"/api/users/{_ann.Id}/disable", null);
        Assert.Equal(HttpStatusCode.Unauthorized, await StatusOfAsync(ann));

        var changed = await As(_bob).PostAsJsonAsync("/api/auth/change-password", new { currentPassword = TestUsers.Password, newPassword = "another long password" });
        // The page says how many were disconnected (#178).
        Assert.Equal(2, (await Json(changed)).GetProperty("disconnectedAssistants").GetInt32());
        Assert.Equal(HttpStatusCode.Unauthorized, await StatusOfAsync(bob.Access));
        Assert.Equal(HttpStatusCode.BadRequest, (await RefreshAsync(bob.ClientId, bob.Refresh)).StatusCode);
    }

    [Fact]
    public async Task You_see_and_end_only_your_own_connections()
    {
        await SetUpAsync();
        var token = (await ConnectAsync(_ann)).Access;
        var mine = (await Json(await As(_ann).GetAsync("/api/me/mcp"))).GetProperty("connections");
        var id = Assert.Single(mine.EnumerateArray()).GetProperty("id").GetGuid();

        Assert.Empty((await Json(await As(_bob).GetAsync("/api/me/mcp"))).GetProperty("connections").EnumerateArray());
        Assert.Equal(HttpStatusCode.NotFound, (await As(_bob).DeleteAsync($"/api/me/mcp/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, await StatusOfAsync(token));

        Assert.Equal(HttpStatusCode.NoContent, (await As(_ann).DeleteAsync($"/api/me/mcp/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, await StatusOfAsync(token));
    }

    [Fact]
    public async Task A_workspace_admin_sees_who_has_connected_and_can_end_it_but_not_what_it_did()
    {
        await SetUpAsync();
        var token = (await ConnectAsync(_ann, canWrite: false)).Access;
        await ConnectAsync(_bob);

        Assert.Equal(HttpStatusCode.Forbidden, (await As(_ann).GetAsync("/api/settings/mcp/connections")).StatusCode);
        var body = await (await As(_admin).GetAsync("/api/settings/mcp/connections")).Content.ReadAsStringAsync();
        var all = JsonDocument.Parse(body).RootElement.EnumerateArray().ToList();
        Assert.Equal(["bob@example.test", "ann@example.test"], all.Select(c => c.GetProperty("userEmail").GetString()));
        Assert.False(all[1].GetProperty("canWrite").GetBoolean());
        Assert.DoesNotContain("calls", body);
        Assert.DoesNotContain(token, body);

        var id = all[1].GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.Forbidden, (await As(_bob).DeleteAsync($"/api/settings/mcp/connections/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, await StatusOfAsync(token));
        Assert.Equal(HttpStatusCode.NoContent, (await As(_admin).DeleteAsync($"/api/settings/mcp/connections/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, await StatusOfAsync(token));
        Assert.Equal(HttpStatusCode.NotFound, (await As(_admin).DeleteAsync($"/api/settings/mcp/connections/{id}")).StatusCode);
        Assert.Single((await Json(await As(_admin).GetAsync("/api/settings/mcp/connections"))).EnumerateArray());
    }

    [Fact]
    public async Task With_one_users_session_and_anothers_token_only_the_token_counts()
    {
        await SetUpAsync();
        var token = (await ConnectAsync(_ann)).Access;
        var browser = CreateApi().CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        (await browser.PostAsJsonAsync("/api/auth/login", new { email = "admin@example.test", password = TestUsers.Password })).EnsureSuccessStatusCode();
        browser.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        await using var client = await McpClient.CreateAsync(new HttpClientTransport(
            new HttpClientTransportOptions { Endpoint = new Uri("https://localhost/api/mcp"), TransportMode = HttpTransportMode.StreamableHttp }, browser));

        // The admin sees both boards, Ann one.
        Assert.Equal("SOC", Assert.Single((await OkAsync(client, "list_boards")).EnumerateArray()).GetProperty("prefix").GetString());
    }

    [Fact]
    public async Task Many_calls_in_one_request_are_not_accepted_so_the_limit_counts_every_call()
    {
        await SetUpAsync();
        var token = (await ConnectAsync(_ann)).Access;

        var response = await PingAsync(token, r => r.Content = JsonContent.Create(
            Enumerable.Range(1, 50).Select(i => new { jsonrpc = "2.0", id = i, method = "tools/list", @params = new { } })));

        Assert.False(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task A_connection_is_limited_per_minute()
    {
        await SetUpAsync();
        var token = (await ConnectAsync(_ann)).Access;

        var answers = new List<HttpStatusCode>();
        for (var i = 0; i < 125; i++)
            answers.Add(await StatusOfAsync(token));

        Assert.Contains(HttpStatusCode.TooManyRequests, answers);
        Assert.Equal(HttpStatusCode.OK, await StatusOfAsync((await ConnectAsync(_bob)).Access)); // someone else isn't affected
    }

    [Fact]
    public async Task Cleanup_leaves_an_approval_that_is_still_being_finished()
    {
        await SetUpAsync();
        var clientId = await RegisterAsync();
        string code = (await DecideAsync(_ann, Decision(clientId)))["code"]!;

        using var scope = Api.Services.CreateScope();
        Assert.Equal(0, await scope.ServiceProvider.GetRequiredService<Application.Mcp.McpConnectionService>().CleanupAsync(CancellationToken.None));

        Assert.Equal(HttpStatusCode.OK, (await ExchangeAsync(clientId, code)).StatusCode);
    }

    [Fact]
    public async Task Cleanup_removes_old_records_and_dead_connections_and_keeps_the_rest()
    {
        await SetUpAsync();
        await ConnectAsync(_ann);
        await ConnectAsync(_bob);
        await DecideAsync(_admin, Decision(await RegisterAsync())); // approved, never finished
        var now = DateTimeOffset.UtcNow;
        await Db.McpConnections.Where(c => c.UserId == _bob.Id).ExecuteUpdateAsync(s => s.SetProperty(c => c.RefreshExpiresAt, now.AddSeconds(-1)));
        await Db.McpConnections.Where(c => c.UserId == _admin.Id).ExecuteUpdateAsync(s => s.SetProperty(c => c.CodeExpiresAt, now.AddSeconds(-1)));
        var ann = await Db.McpConnections.Where(c => c.UserId == _ann.Id).Select(c => c.Id).SingleAsync();
        Db.McpCalls.AddRange(new McpCall { Id = Guid.NewGuid(), ConnectionId = ann, At = now.AddDays(-31), Tool = "old" }, new McpCall { Id = Guid.NewGuid(), ConnectionId = ann, At = now.AddDays(-29), Tool = "recent" });
        await Db.SaveChangesAsync();

        using var scope = Api.Services.CreateScope();
        Assert.Equal(3, await scope.ServiceProvider.GetRequiredService<Application.Mcp.McpConnectionService>().CleanupAsync(CancellationToken.None));

        Assert.Equal(ann, (await NewContext().McpConnections.SingleAsync()).Id);
        Assert.Equal("recent", (await NewContext().McpCalls.SingleAsync()).Tool);
    }

    // ---- Tools ----

    private static readonly string[] Reads = ["get_board", "get_help", "get_ticket", "list_boards", "list_tickets", "my_permissions", "my_tasks", "search_tickets"];
    private static readonly string[] Writes =
    [
        "add_comment", "add_label", "archive_ticket", "assign_ticket", "create_ticket", "duplicate_ticket", "edit_comment", "move_ticket", "remove_label",
        "report_feedback", "restore_ticket", "set_field", "set_reporter", "unassign_ticket", "unwatch_ticket", "update_ticket", "watch_ticket",
    ];

    /// <summary>A call of every tool added in #284, to a ticket of this board.</summary>
    private static (string Tool, object Args)[] MoreWrites(string ticket) =>
    [
        ("archive_ticket", new { ticket }), ("restore_ticket", new { ticket }), ("duplicate_ticket", new { ticket }),
        ("add_label", new { ticket, label = "Press" }), ("remove_label", new { ticket, label = "Press" }), ("set_reporter", new { ticket, person = "me" }),
        ("set_field", new { ticket, field = "Budget", value = "1" }), ("edit_comment", new { ticket, commentId = Guid.NewGuid().ToString(), text = "No" }),
        ("watch_ticket", new { ticket }), ("unwatch_ticket", new { ticket }),
    ];

    [Fact]
    public async Task A_read_only_connection_neither_lists_nor_runs_a_tool_that_changes_something()
    {
        await SetUpAsync();
        await TicketAsync(_soc, "Launch");
        await using var reader = await OpenAsync((await ConnectAsync(_ann, canWrite: false)).Access);
        await using var writer = await OpenAsync((await ConnectAsync(_ann)).Access);

        Assert.Equal(Reads, (await reader.ListToolsAsync()).Select(t => t.Name).Order(StringComparer.Ordinal));
        Assert.Equal(Reads.Concat(Writes).Order(StringComparer.Ordinal), (await writer.ListToolsAsync()).Select(t => t.Name).Order(StringComparer.Ordinal));

        foreach (var (tool, args) in new (string, object)[]
                 {
                     ("create_ticket", new { board = "SOC", title = "No" }), ("update_ticket", new { ticket = "SOC-001", title = "No" }),
                     ("move_ticket", new { ticket = "SOC-001", column = "Done" }), ("assign_ticket", new { ticket = "SOC-001", person = "me" }),
                     ("unassign_ticket", new { ticket = "SOC-001", person = "me" }), ("add_comment", new { ticket = "SOC-001", text = "No" }),
                     ("report_feedback", Problem()),
                 }.Concat(MoreWrites("SOC-001")))
            Assert.Contains("can only read", await ErrorAsync(reader, tool, args));
        var ticket = await NewContext().Tickets.SingleAsync();
        Assert.Equal(("Launch", false), (ticket.Title, ticket.IsArchived));
        Assert.Empty(await NewContext().Comments.ToListAsync());
        Assert.Empty(await NewContext().FeedbackReports.ToListAsync());
        Assert.Contains("report_feedback", reader.ServerInstructions); // it hears why the tool isn't there
    }

    [Fact]
    public async Task The_help_pages_can_be_read_by_topic()
    {
        await SetUpAsync();
        await using var client = await OpenAsync((await ConnectAsync(_ann, canWrite: false)).Access);

        var topics = (await OkAsync(client, "get_help")).EnumerateArray().ToList();
        Assert.Contains(topics, t => t.GetProperty("topic").GetString() == "archive");
        Assert.All(topics, t => Assert.False(t.TryGetProperty("text", out var text) && text.ValueKind == JsonValueKind.String)); // only the list
        // What a topic explains can be seen without opening it (#283).
        string TopicWith(string section) => Assert.Single(topics, t => t.GetProperty("sections").EnumerateArray().Any(s => s.GetString() == section)).GetProperty("topic").GetString()!;
        Assert.Equal("boards", TopicWith("Description templates"));
        Assert.Equal("recurring", TopicWith("Setting one up"));
        Assert.All(topics, t => Assert.NotEmpty(t.GetProperty("sections").EnumerateArray()));
        var page = Assert.Single((await OkAsync(client, "get_help", new { topic = "Archive" })).EnumerateArray());
        Assert.Contains("auto-archive", page.GetProperty("text").GetString(), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Choose from: boards, tickets", await ErrorAsync(client, "get_help", new { topic = "nonsense" }));
    }

    [Fact]
    public async Task Permissions_are_the_callers_own_and_say_who_can_do_the_rest()
    {
        await SetUpAsync();
        await using var member = await OpenAsync((await ConnectAsync(_ann, canWrite: false)).Access);
        await using var admin = await OpenAsync((await ConnectAsync(_admin, canWrite: false)).Access);
        static string Texts(JsonElement e, string list) => string.Join("|", e.GetProperty(list).EnumerateArray().Select(x => x.GetString()));

        var workspace = await OkAsync(member, "my_permissions");
        Assert.Equal("Workspace Member", workspace.GetProperty("workspaceRole").GetString());
        Assert.Empty(workspace.GetProperty("can").EnumerateArray());
        Assert.Contains("Create boards: Workspace Admin", Texts(workspace, "cannot"));
        Assert.Empty((await OkAsync(admin, "my_permissions")).GetProperty("cannot").EnumerateArray());

        var board = await OkAsync(member, "my_permissions", new { board = "SOC" });
        Assert.Contains("Create tickets", Texts(board, "can"));
        // Every board permission is on exactly one side.
        Assert.Equal(Enum.GetValues<Permission>().Count(p => p.Scope() == PermissionScope.Board),
            board.GetProperty("can").GetArrayLength() + board.GetProperty("cannot").GetArrayLength());

        await NewContext().Boards.Where(b => b.Prefix == "SOC").ExecuteUpdateAsync(s => s.SetProperty(b => b.IsArchived, true));
        var archived = await OkAsync(member, "my_permissions", new { board = "SOC" });
        Assert.True(archived.GetProperty("boardIsArchived").GetBoolean());
        Assert.Contains("read-only once archived", Texts(archived, "cannot"));
        Assert.DoesNotContain("Create tickets", Texts(archived, "can"));
        Assert.Contains("archived", archived.GetProperty("note").GetString());
        // An admin isn't sent to a Workspace Admin: there the board's state is the reason.
        Assert.DoesNotContain("Workspace Admin", Texts(await OkAsync(admin, "my_permissions", new { board = "SOC" }), "cannot"));
    }

    [Fact]
    public async Task A_board_you_are_not_on_does_not_exist_for_any_tool()
    {
        await SetUpAsync();
        await TicketAsync(_web, "Secret relaunch");
        await using var client = await OpenAsync((await ConnectAsync(_ann)).Access);

        Assert.Equal("SOC", Assert.Single((await OkAsync(client, "list_boards")).EnumerateArray()).GetProperty("prefix").GetString());
        Assert.Empty((await OkAsync(client, "search_tickets", new { query = "Secret" })).EnumerateArray());
        foreach (var (tool, args) in new (string, object)[]
                 {
                     ("get_board", new { board = "WEB" }), ("my_permissions", new { board = "WEB" }), ("list_tickets", new { board = "Website" }), ("create_ticket", new { board = "WEB", title = "x" }),
                     ("get_ticket", new { ticket = "WEB-001" }), ("update_ticket", new { ticket = "WEB-001", title = "x" }), ("move_ticket", new { ticket = "WEB-001", column = "Done" }),
                     ("assign_ticket", new { ticket = "WEB-001", person = "me" }), ("unassign_ticket", new { ticket = "WEB-001", person = "me" }), ("add_comment", new { ticket = "WEB-001", text = "x" }),
                 }.Concat(MoreWrites("WEB-001")))
            Assert.Contains("not found", await ErrorAsync(client, tool, args));
        Assert.Equal(await ErrorAsync(client, "get_ticket", new { ticket = "WEB-001" }), await ErrorAsync(client, "get_ticket", new { ticket = "NOPE-001" }));
        var secret = await NewContext().Tickets.Include(t => t.Watchers).SingleAsync();
        Assert.Equal(("Secret relaunch", false), (secret.Title, secret.IsArchived));
        Assert.DoesNotContain(secret.Watchers, w => w.UserId == _ann.Id);
    }

    [Fact]
    public async Task Text_with_signs_that_look_like_tags_arrives_as_it_was_written()
    {
        await SetUpAsync();
        await using var client = await OpenAsync((await ConnectAsync(_ann)).Access);

        await OkAsync(client, "create_ticket", new { board = "social", title = "Form", description = "Press <Enter> to send\nMail Jan <jan@example.com>\n\nif (a<b && c>d)" });
        await OkAsync(client, "add_comment", new { ticket = "SOC-001", text = "See <https://example.com>" });

        var ticket = await OkAsync(client, "get_ticket", new { ticket = "SOC-001" });
        Assert.Equal("<p>Press &lt;Enter&gt; to send<br>Mail Jan &lt;jan@example.com&gt;</p><p>if (a&lt;b &amp;&amp; c&gt;d)</p>", ticket.GetProperty("descriptionHtml").GetString());
        Assert.Contains("See &lt;https://example.com&gt;", Assert.Single(ticket.GetProperty("comments").EnumerateArray()).GetProperty("html").GetString());

        var hit = Assert.Single((await OkAsync(client, "search_tickets", new { query = "see <https" })).EnumerateArray()); // in the comment (#259)
        Assert.Equal(("SOC-001", "See <https://example.com>", true),
            (hit.GetProperty("ticket").GetString(), hit.GetProperty("snippet").GetString(), hit.GetProperty("inComment").GetBoolean()));
    }

    [Fact]
    public async Task Working_with_a_ticket_leaves_the_same_traces_as_in_the_app()
    {
        await SetUpAsync();
        await using var client = await OpenAsync((await ConnectAsync(_ann)).Access);

        var created = await OkAsync(client, "create_ticket", new
        {
            board = "social", title = "Newsletter", description = "First <b>draft</b>\u0000".Replace("\u0000", "<script>alert(1)</script>"), dueDate = "2026-12-31", priority = "high",
        });
        var row = created.GetProperty("ticket");
        Assert.Equal("SOC-001", row.GetProperty("ticket").GetString());
        Assert.Equal("To Do", row.GetProperty("column").GetString());
        Assert.Equal("https://kanban.example.test/b/SOC/SOC-001", row.GetProperty("url").GetString());
        Assert.DoesNotContain("script", created.GetProperty("descriptionHtml").GetString());

        await OkAsync(client, "assign_ticket", new { ticket = "soc-1", person = "bob" });
        await OkAsync(client, "assign_ticket", new { ticket = "SOC-001", person = "me" });
        await OkAsync(client, "add_comment", new { ticket = "SOC-001", text = "Is 3 < 5?\nYes & no" });
        await OkAsync(client, "update_ticket", new { ticket = "SOC-001", title = "Winter newsletter" });
        await OkAsync(client, "unassign_ticket", new { ticket = "SOC-001", person = "Bob" });
        Assert.Equal("SOC-001", Assert.Single((await OkAsync(client, "my_tasks")).GetProperty("tickets").EnumerateArray()).GetProperty("ticket").GetString());
        Assert.Empty((await OkAsync(client, "list_tickets", new { board = "SOC", dueBefore = "2026-12-30" })).GetProperty("tickets").EnumerateArray());
        await OkAsync(client, "move_ticket", new { ticket = "SOC-001", column = "done" });

        // The board's own fields that are filled in, as people read them, hidden or not (#197).
        var db = NewContext();
        var option = new CustomFieldOption { Id = Guid.NewGuid(), Name = "Web shop", NormalizedName = "WEB SHOP" };
        CustomField Own(string name, CustomFieldType type) => new() { Id = Guid.NewGuid(), BoardId = _soc.Id, Name = name, NormalizedName = name.ToUpperInvariant(), Type = type, CreatedAt = DateTimeOffset.UtcNow };
        var (channel, approved, budget) = (Own("Channel", CustomFieldType.Dropdown), Own("Approved", CustomFieldType.Checkbox), Own("Budget", CustomFieldType.Number));
        channel.Options.Add(option);
        db.CustomFields.AddRange(channel, approved, budget);
        var ticketId = await db.Tickets.Where(t => t.BoardId == _soc.Id).Select(t => t.Id).SingleAsync();
        db.TicketFieldValues.AddRange(new TicketFieldValue { TicketId = ticketId, Field = channel, OptionId = option.Id }, new TicketFieldValue { TicketId = ticketId, Field = approved, Value = "true" });
        await db.SaveChangesAsync();
        await NewContext().Boards.Where(b => b.Id == _soc.Id).ExecuteUpdateAsync(s => s
            .SetProperty(b => b.FieldOrder, new[] { approved.Key, channel.Key }).SetProperty(b => b.HiddenFields, new[] { channel.Key }));

        var final = await OkAsync(client, "get_ticket", new { ticket = "SOC-001" });
        Assert.Equal(["Approved: Yes", "Channel: Web shop"], final.GetProperty("customFields").EnumerateArray()
            .Select(f => $"{f.GetProperty("name").GetString()}: {f.GetProperty("value").GetString()}"));
        Assert.True(final.GetProperty("isDone").GetBoolean());
        Assert.Contains("draft", final.GetProperty("descriptionHtml").GetString()); // an edit of the title kept the rest
        Assert.Equal("2026-12-31", final.GetProperty("ticket").GetProperty("dueDate").GetString());
        Assert.Equal("High", final.GetProperty("ticket").GetProperty("priority").GetString());
        Assert.Contains("3 &lt; 5?<br>Yes &amp; no", Assert.Single(final.GetProperty("comments").EnumerateArray()).GetProperty("html").GetString());

        var activity = await NewContext().TicketActivity.Where(a => a.ActorId == _ann.Id).Select(a => a.Type).ToListAsync();
        foreach (var type in new[] { TicketActivityType.Created, TicketActivityType.AssigneeAdded, TicketActivityType.AssigneeRemoved,
                     TicketActivityType.CommentAdded, TicketActivityType.TitleChanged, TicketActivityType.StatusChanged })
            Assert.Contains(type, activity);
        Assert.NotEmpty(await NewContext().InboxItems.Where(i => i.RecipientId == _bob.Id).ToListAsync());
    }

    private async Task<CustomField> OwnFieldAsync(string name, CustomFieldType type, params string[] options)
    {
        var field = new CustomField { Id = Guid.NewGuid(), BoardId = _soc.Id, Name = name, NormalizedName = name.ToUpperInvariant(), Type = type, CreatedAt = DateTimeOffset.UtcNow };
        field.Options.AddRange(options.Select((o, i) => new CustomFieldOption { Id = Guid.NewGuid(), Name = o, NormalizedName = o.ToUpperInvariant(), Position = i }));
        var db = NewContext();
        db.CustomFields.Add(field);
        await db.SaveChangesAsync();
        return field;
    }

    private async Task<List<TicketActivityType>> ActivityOfAsync(User user) =>
        await NewContext().TicketActivity.Where(a => a.ActorId == user.Id).OrderBy(a => a.CreatedAt).Select(a => a.Type).ToListAsync();

    [Fact]
    public async Task Archiving_labels_reporter_and_a_copy_leave_the_same_traces_as_in_the_app()
    {
        await SetUpAsync();
        await TicketAsync(_soc, "Launch"); // the admin made it, and watches it
        var db = NewContext();
        db.Labels.AddRange(new Label { Id = Guid.NewGuid(), BoardId = _soc.Id, Name = "Press", NormalizedName = "PRESS" }, new Label { Id = Guid.NewGuid(), BoardId = _web.Id, Name = "Secret", NormalizedName = "SECRET" });
        await db.SaveChangesAsync();
        await using var client = await OpenAsync((await ConnectAsync(_ann)).Access);

        Assert.Equal("Press", (await OkAsync(client, "add_label", new { ticket = "SOC-001", label = "press" })).GetProperty("ticket").GetProperty("labels")[0].GetString());
        var unknown = await ErrorAsync(client, "add_label", new { ticket = "SOC-001", label = "Secret" }); // another board's: no new label, and no word about it
        Assert.Contains("This board has: Press.", unknown);
        Assert.Equal(2, await NewContext().Labels.CountAsync());
        Assert.Equal("bob", (await OkAsync(client, "set_reporter", new { ticket = "SOC-001", person = "Bob" })).GetProperty("reporter").GetString());

        var copy = await OkAsync(client, "duplicate_ticket", new { ticket = "SOC-001" });
        Assert.Equal(("SOC-002", "Press"), (copy.GetProperty("ticket").GetProperty("ticket").GetString(), copy.GetProperty("ticket").GetProperty("labels")[0].GetString()));
        Assert.Empty((await OkAsync(client, "remove_label", new { ticket = "SOC-001", label = "Press" })).GetProperty("ticket").GetProperty("labels").EnumerateArray());

        Assert.True((await OkAsync(client, "archive_ticket", new { ticket = "SOC-001" })).GetProperty("isArchived").GetBoolean());
        await OkAsync(client, "archive_ticket", new { ticket = "SOC-001" }); // again: nothing happens
        Assert.Contains("read-only", await ErrorAsync(client, "add_label", new { ticket = "SOC-001", label = "Press" }));
        Assert.Equal("SOC-002", Assert.Single((await OkAsync(client, "list_tickets", new { board = "SOC" })).GetProperty("tickets").EnumerateArray()).GetProperty("ticket").GetString());
        Assert.False((await OkAsync(client, "restore_ticket", new { ticket = "SOC-001" })).GetProperty("isArchived").GetBoolean());

        Assert.Equal([TicketActivityType.LabelAdded, TicketActivityType.ReporterChanged, TicketActivityType.CreatedAsCopy, TicketActivityType.LabelRemoved, TicketActivityType.Archived, TicketActivityType.Restored],
            await ActivityOfAsync(_ann));
        Assert.Equal(2, await NewContext().Tickets.CountAsync(t => !t.IsArchived));
    }

    [Fact]
    public async Task The_boards_own_fields_are_listed_with_their_options_and_filled_in_by_name()
    {
        await SetUpAsync();
        await TicketAsync(_soc, "Launch");
        await using var client = await OpenAsync((await ConnectAsync(_ann)).Access);
        Assert.Contains("no fields of its own", await ErrorAsync(client, "set_field", new { ticket = "SOC-001", field = "Budget", value = "1" }));
        await OwnFieldAsync("Channel", CustomFieldType.Dropdown, "Web shop", "Newsletter");
        await OwnFieldAsync("Budget", CustomFieldType.Number);
        await OwnFieldAsync("Approved", CustomFieldType.Checkbox);
        await OwnFieldAsync("Live on", CustomFieldType.Date);
        await OwnFieldAsync("Slogan", CustomFieldType.Text);

        await Db.Boards.Where(b => b.Prefix == "SOC").ExecuteUpdateAsync(s => s.SetProperty(b => b.Subtitle, "Plan: https://example.com/plan"));
        Assert.Equal("Plan: https://example.com/plan", (await OkAsync(client, "get_board", new { board = "SOC" })).GetProperty("subtitle").GetString());
        var fields = (await OkAsync(client, "get_board", new { board = "SOC" })).GetProperty("customFields").EnumerateArray().ToDictionary(f => f.GetProperty("name").GetString()!);
        Assert.Equal(5, fields.Count); // not the built-in ones
        Assert.Equal("Dropdown", fields["Channel"].GetProperty("type").GetString());
        Assert.Equal(["Web shop", "Newsletter"], fields["Channel"].GetProperty("options").EnumerateArray().Select(o => o.GetString()));

        async Task<string?> Set(string field, string? value) => (await OkAsync(client, "set_field", new { ticket = "SOC-001", field, value })).GetProperty("customFields").EnumerateArray()
            .Where(f => string.Equals(f.GetProperty("name").GetString(), field, StringComparison.OrdinalIgnoreCase)).Select(f => f.GetProperty("value").GetString()).SingleOrDefault();
        Assert.Equal("Newsletter", await Set("channel", "newsletter"));
        Assert.Equal("1250.5", await Set("Budget", "1250.50"));
        Assert.Equal("Yes", await Set("Approved", "yes"));
        Assert.Null(await Set("Approved", "no"));
        Assert.Equal("2026-12-31", await Set("Live on", "2026-12-31"));
        Assert.Equal("Buy <now>", await Set("Slogan", " Buy <now> "));
        Assert.Null(await Set("Slogan", ""));
        Assert.Null(await Set("Budget", null));

        foreach (var (field, value, says) in new[] { ("Channel", "Radio", "Web shop, Newsletter"), ("Budget", "a lot", "number"), ("Approved", "maybe", "yes or no"), ("Live on", "31/12/2026", "2026-12-31"), ("Priority", "High", "Channel") })
            Assert.Contains(says, await ErrorAsync(client, "set_field", new { ticket = "SOC-001", field, value }));
        Assert.Equal(8, (await ActivityOfAsync(_ann)).Count(t => t == TicketActivityType.FieldChanged));
    }

    [Fact]
    public async Task A_comment_is_changed_only_by_its_author_and_on_its_own_ticket()
    {
        await SetUpAsync();
        await TicketAsync(_soc, "Launch");
        await TicketAsync(_soc, "Other");
        await using var ann = await OpenAsync((await ConnectAsync(_ann)).Access);
        await using var bob = await OpenAsync((await ConnectAsync(_bob)).Access);
        await OkAsync(ann, "add_comment", new { ticket = "SOC-001", text = "Ready at 3" });
        var commentId = Assert.Single((await OkAsync(ann, "get_ticket", new { ticket = "SOC-001" })).GetProperty("comments").EnumerateArray()).GetProperty("id").GetString();

        Assert.Contains("Only its author", await ErrorAsync(bob, "edit_comment", new { ticket = "SOC-001", commentId, text = "Never" }));
        Assert.Contains("no such comment", await ErrorAsync(ann, "edit_comment", new { ticket = "SOC-002", commentId, text = "Never" }));
        Assert.Contains("no such comment", await ErrorAsync(ann, "edit_comment", new { ticket = "SOC-001", commentId = "1", text = "Never" }));
        Assert.Equal("<p>Ready at 3</p>", (await NewContext().Comments.SingleAsync()).Body);

        Assert.Equal("<p>Ready at 4 &lt;sharp&gt;</p>", (await OkAsync(ann, "edit_comment", new { ticket = "SOC-001", commentId, text = "Ready at 4 <sharp>" })).GetProperty("html").GetString());
        Assert.NotNull((await NewContext().Comments.SingleAsync()).EditedAt);
    }

    [Fact]
    public async Task Watching_is_only_for_yourself_and_tells_nobody()
    {
        await SetUpAsync();
        await TicketAsync(_soc, "Launch");
        await using var client = await OpenAsync((await ConnectAsync(_ann)).Access);
        Task<List<Guid>> Watchers() => NewContext().TicketWatchers.Select(w => w.UserId).ToListAsync();
        foreach (var tool in (await client.ListToolsAsync()).Where(t => t.Name is "watch_ticket" or "unwatch_ticket"))
            Assert.Equal("ticket", Assert.Single(tool.JsonSchema.GetProperty("properties").EnumerateObject()).Name); // no way to name someone else

        Assert.False((await OkAsync(client, "get_ticket", new { ticket = "SOC-001" })).GetProperty("youWatch").GetBoolean());
        Assert.True((await OkAsync(client, "watch_ticket", new { ticket = "SOC-001" })).GetProperty("youWatch").GetBoolean());
        Assert.Equal(new[] { _admin.Id, _ann.Id }.Order(), (await Watchers()).Order());
        Assert.False((await OkAsync(client, "unwatch_ticket", new { ticket = "SOC-001" })).GetProperty("youWatch").GetBoolean());
        Assert.Equal([_admin.Id], await Watchers());

        Assert.Empty(await ActivityOfAsync(_ann));
        Assert.Empty(await NewContext().InboxItems.ToListAsync());
    }

    [Fact]
    public async Task What_replaces_or_hides_something_says_so_and_the_rest_does_not()
    {
        await SetUpAsync();
        await using var client = await OpenAsync((await ConnectAsync(_ann)).Access);
        Assert.Equal(["archive_ticket", "edit_comment", "set_field", "set_reporter", "update_ticket"], (await client.ListToolsAsync())
            .Where(t => t.ProtocolTool.Annotations is { ReadOnlyHint: not true, DestructiveHint: not false }).Select(t => t.Name).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Empty_text_clears_a_field_and_a_missing_one_is_left_alone()
    {
        await SetUpAsync();
        await using var client = await OpenAsync((await ConnectAsync(_ann)).Access);
        await OkAsync(client, "create_ticket", new { board = "SOC", title = "A", description = "Text", dueDate = "2026-12-31", priority = "Low" });

        await OkAsync(client, "update_ticket", new { ticket = "SOC-001", dueDate = "" });

        var ticket = await NewContext().Tickets.SingleAsync();
        Assert.Null(ticket.DueDate);
        Assert.Equal(TicketPriority.Low, ticket.Priority);
        Assert.NotNull(ticket.Description);
    }

    [Fact]
    public async Task Mistakes_come_back_as_text_the_assistant_can_use()
    {
        await SetUpAsync();
        await TicketAsync(_soc, "Launch");
        await using var client = await OpenAsync((await ConnectAsync(_ann)).Access);

        Assert.Contains("In Progress", await ErrorAsync(client, "move_ticket", new { ticket = "SOC-001", column = "Doing" }));
        Assert.Contains("bob", await ErrorAsync(client, "assign_ticket", new { ticket = "SOC-001", person = "Zoe" }));
        Assert.Contains("dueDate", await ErrorAsync(client, "update_ticket", new { ticket = "SOC-001", dueDate = "31/12/2026" }));
        Assert.Contains("Urgent", await ErrorAsync(client, "update_ticket", new { ticket = "SOC-001", priority = "5" }));
        Assert.Contains("title", await ErrorAsync(client, "create_ticket", new { board = "SOC", title = "" }));
        Assert.Contains("arguments", await ErrorAsync(client, "get_ticket"));
        Assert.Empty(await NewContext().Tickets.Where(t => t.Number > 1).ToListAsync());
    }

    [Fact]
    public async Task A_refused_description_says_the_ticket_exists_so_it_is_not_created_twice()
    {
        await SetUpAsync();
        await using var client = await OpenAsync((await ConnectAsync(_ann)).Access);

        var error = await ErrorAsync(client, "create_ticket", new { board = "SOC", title = "Long", description = new string('x', 200_000) });

        Assert.Contains("SOC-001 was created", error);
        Assert.Equal("Long", (await NewContext().Tickets.SingleAsync()).Title);
    }

    [Fact]
    public async Task Without_a_not_started_column_a_new_ticket_goes_to_the_backlog_not_to_done()
    {
        await SetUpAsync();
        await Db.Columns.Where(c => c.BoardId == _soc.Id && c.Category != ColumnCategory.Backlog && c.Category != ColumnCategory.Done).ExecuteDeleteAsync();
        await using var client = await OpenAsync((await ConnectAsync(_ann)).Access);

        var created = await OkAsync(client, "create_ticket", new { board = "SOC", title = "x" });

        Assert.Equal("Backlog", created.GetProperty("ticket").GetProperty("column").GetString());
    }

    [Fact]
    public async Task The_owner_sees_changes_and_errors_but_not_successful_reads()
    {
        await SetUpAsync();
        var c = await ConnectAsync(_ann);
        await using var client = await OpenAsync(c.Access);
        await OkAsync(client, "list_boards");
        await OkAsync(client, "create_ticket", new { board = "SOC", title = "Private words" });
        await ErrorAsync(client, "get_ticket", new { ticket = "WEB-001" });

        var body = await (await As(_ann).GetAsync("/api/me/mcp")).Content.ReadAsStringAsync();
        var connection = Assert.Single(JsonDocument.Parse(body).RootElement.GetProperty("connections").EnumerateArray());

        Assert.NotEqual(JsonValueKind.Null, connection.GetProperty("lastUsedAt").ValueKind);
        var calls = connection.GetProperty("calls").EnumerateArray().Select(x => (x.GetProperty("tool").GetString(), x.GetProperty("target").GetString(), Failed: x.GetProperty("error").GetString() is not null));
        Assert.Equal([("get_ticket", "WEB-001", true), ("create_ticket", "SOC", false)], calls);
        Assert.DoesNotContain("Private words", body);
        Assert.DoesNotContain(c.Access, body);
    }

    // ---- Feedback (#198) ----

    private static Dictionary<string, object?> Problem(string summary = "The board stays empty after a filter") => new()
    {
        ["type"] = "problem", ["summary"] = summary, ["whatTheyDid"] = "Opened SOC and filtered on the label Print",
        ["whatTheyExpected"] = "The three tickets with that label", ["whatHappened"] = "No tickets at all,\neven after clearing the filter",
        ["howOften"] = "Every time", ["howMuchItGetsInTheWay"] = "Reloading the page helps",
    };

    private static readonly Dictionary<string, object?> Wish = new()
    {
        ["type"] = "Change", ["summary"] = "Print a board on paper", ["whatTheyWantToAchieve"] = "Hang the planning on the wall for people without an account",
        ["howTheyDoItNow"] = "With a screenshot that cuts off half", ["whatWouldHelp"] = "A print view of the whole board", ["howImportant"] = "Every Monday, for the whole team",
    };

    private async Task<JsonElement> FeedbackAsync(string path = "") => await Json(await As(_admin).GetAsync("/api/feedback" + path));

    [Fact]
    public async Task Anyone_connected_can_report_and_a_workspace_admin_reads_closes_and_deletes_it()
    {
        await SetUpAsync();
        await using var client = await OpenAsync((await ConnectAsync(_ann)).Access);
        Assert.Contains("Sent to the people who run this app", (await OkAsync(client, "report_feedback", Problem())).GetProperty("result").GetString());
        await OkAsync(client, "report_feedback", Wish);

        var list = await FeedbackAsync();
        Assert.Equal((2, 2), (list.GetProperty("open").GetInt32(), list.GetProperty("total").GetInt32()));
        Assert.Equal([("Change", "Print a board on paper", "ann"), ("Problem", "The board stays empty after a filter", "ann")],
            list.GetProperty("reports").EnumerateArray().Select(r => (r.GetProperty("type").GetString(), r.GetProperty("summary").GetString(), r.GetProperty("reporter").GetString())));
        var id = list.GetProperty("reports")[1].GetProperty("id").GetGuid();
        var report = await FeedbackAsync($"/{id}");
        Assert.Equal(["Did", "Expected", "Happened", "Frequency", "Impact"], report.GetProperty("answers").EnumerateArray().Select(a => a.GetProperty("question").GetString()));
        Assert.Equal("No tickets at all,\neven after clearing the filter", report.GetProperty("answers")[2].GetProperty("text").GetString());
        Assert.Matches(@"^\d+\.\d+\.\d+$", report.GetProperty("appVersion").GetString());

        foreach (var _ in new[] { 1, 2 }) // twice is fine
            Assert.Equal(HttpStatusCode.NoContent, (await As(_admin).PutAsJsonAsync($"/api/feedback/{id}/done", new { done = true })).StatusCode);
        Assert.Equal("1", await (await As(_admin).GetAsync("/api/feedback/open-count")).Content.ReadAsStringAsync());
        Assert.Equal(id, Assert.Single((await FeedbackAsync("?done=true")).GetProperty("reports").EnumerateArray()).GetProperty("id").GetGuid());
        await As(_admin).PutAsJsonAsync($"/api/feedback/{id}/done", new { done = false });
        Assert.Equal(2, (await FeedbackAsync()).GetProperty("open").GetInt32());

        Assert.Equal(HttpStatusCode.NoContent, (await As(_admin).DeleteAsync($"/api/feedback/{id}")).StatusCode);
        Assert.Equal(4, await NewContext().Set<FeedbackAnswer>().CountAsync()); // its answers went along
        foreach (var gone in new[] { await As(_admin).GetAsync($"/api/feedback/{id}"), await As(_admin).DeleteAsync($"/api/feedback/{id}"),
                     await As(_admin).PutAsJsonAsync($"/api/feedback/{id}/done", new { done = true }) })
            Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);
    }

    [Fact]
    public async Task Only_who_manages_the_workspace_sees_reports_not_even_their_sender()
    {
        await SetUpAsync();
        await using var client = await OpenAsync((await ConnectAsync(_ann)).Access);
        await OkAsync(client, "report_feedback", Problem());
        var id = (await NewContext().FeedbackReports.SingleAsync()).Id;
        foreach (var response in new[]
                 {
                     await As(_ann).GetAsync("/api/feedback"), await As(_ann).GetAsync("/api/feedback/open-count"), await As(_ann).GetAsync($"/api/feedback/{id}"),
                     await As(_ann).PutAsJsonAsync($"/api/feedback/{id}/done", new { done = true }), await As(_ann).DeleteAsync($"/api/feedback/{id}"),
                 })
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        // Nor in the list of what the assistant did: that it reported something is there, not what.
        var calls = await (await As(_ann).GetAsync("/api/me/mcp")).Content.ReadAsStringAsync();
        Assert.Contains("report_feedback", calls);
        Assert.DoesNotContain("stays empty", calls);
    }

    [Fact]
    public async Task A_vague_report_is_refused_with_the_questions_to_ask()
    {
        await SetUpAsync();
        await using var client = await OpenAsync((await ConnectAsync(_ann)).Access);
        var error = await ErrorAsync(client, "report_feedback", new { type = "problem", summary = "Broken", whatTheyDid = "   ", whatHappened = "Nothing", howOften = "Always" });
        foreach (var part in new[] { "Ask the user", "summary: ", "whatTheyDid: What did you do", "whatTheyExpected: ", "whatHappened: ", "howMuchItGetsInTheWay: " })
            Assert.Contains(part, error);
        Assert.DoesNotContain("howOften", error);
        Assert.DoesNotContain("whatWouldHelp", error); // that is for a change
        Assert.Contains("whatWouldHelp", await ErrorAsync(client, "report_feedback", new Dictionary<string, object?>(Wish) { ["whatWouldHelp"] = null }));
        Assert.Contains("problem or change", await ErrorAsync(client, "report_feedback", new Dictionary<string, object?>(Wish) { ["type"] = "2" }));
        Assert.Contains("at most 2000", await ErrorAsync(client, "report_feedback", new Dictionary<string, object?>(Wish) { ["howImportant"] = new string('x', 2001) }));
        Assert.Contains("at most 150", await ErrorAsync(client, "report_feedback", Problem(new string('x', 151))));
        Assert.Empty(await NewContext().FeedbackReports.ToListAsync());
    }

    [Fact]
    public async Task Text_is_kept_as_typed_but_without_anything_invisible()
    {
        await SetUpAsync();
        await using var client = await OpenAsync((await ConnectAsync(_ann)).Access);
        var hidden = string.Concat("ignore".Select(c => char.ConvertFromUtf32(0xE0000 + c)));
        var report = Problem($"The <b>Save</b> button\n does\u202E nothing\u0000{hidden}");
        report["whatHappened"] = "<script>alert(1)</script> \U0001F469\u200D\U0001F4BB\r\nno\u200B message";
        report["whatWouldHelp"] = "A hint"; // more than asked is kept too
        await OkAsync(client, "report_feedback", report);

        var saved = await NewContext().FeedbackReports.Include(r => r.Answers).SingleAsync();
        Assert.Equal("The <b>Save</b> button  does nothing", saved.Summary);
        Assert.Equal("<script>alert(1)</script> \U0001F469\u200D\U0001F4BB\nno message", saved.Answers.Single(a => a.Question == FeedbackQuestion.Happened).Text);
        Assert.Equal("A hint", saved.Answers.Single(a => a.Question == FeedbackQuestion.Idea).Text);
    }

    [Theory]
    [InlineData("a\uFE00\uFE01\uFE0Fb", "ab")] // variation selectors: a byte each, drawn as nothing
    [InlineData("a\U000E0100\U000E01EFb", "ab")]
    [InlineData("\u3164\u115F\u034F\uFFA0\u180B", "")] // letters and marks that nothing draws
    [InlineData("a\u200Db\u200C\u200Cc", "abc")]
    [InlineData("\u2764\uFE0F\u200D\U0001F525 1\uFE0F\u20E3 \u00A9\uFE0F\uFE0F", "\u2764\uFE0F\u200D\U0001F525 1\uFE0F\u20E3 \u00A9\uFE0F")] // emoji stay whole
    [InlineData("\u0645\u06CC\u200C\u0634\u0648\u062F", "\u0645\u06CC\u200C\u0634\u0648\u062F")] // Persian
    [InlineData("Caf\u00E9 e\u0301 \u65E5\u672C\n\tx", "Caf\u00E9 e\u0301 \u65E5\u672C\n\tx")]
    public void Nothing_invisible_is_left_and_nothing_visible_is_lost(string typed, string kept)
    {
        Assert.Equal(kept, FeedbackReport.Clean(typed));
    }

    [Fact]
    public async Task One_person_can_send_ten_a_day_also_when_they_come_at_once()
    {
        await SetUpAsync();
        var token = (await ConnectAsync(_ann)).Access;
        await using var client = await OpenAsync(token);
        var db = NewContext();
        for (var i = 0; i < 8; i++)
            db.FeedbackReports.Add(new FeedbackReport { Id = Guid.NewGuid(), Summary = $"Report {i}", ReporterId = _ann.Id, CreatedAt = DateTimeOffset.UtcNow, AppVersion = "0.0.0" });
        await db.SaveChangesAsync();

        var results = await Task.WhenAll(Enumerable.Range(0, 5).Select(i => CallAsync(client, "report_feedback", Problem($"At the same time {i}"))));
        Assert.Equal(2, results.Count(r => r.IsError != true));
        Assert.All(results.Where(r => r.IsError == true), r => Assert.Contains("Try again tomorrow", TextOf(r)));
        await using (var bob = await OpenAsync((await ConnectAsync(_bob)).Access))
            await OkAsync(bob, "report_feedback", Problem()); // someone else still can

        await NewContext().FeedbackReports.ExecuteUpdateAsync(s => s.SetProperty(r => r.CreatedAt, r => r.CreatedAt.AddDays(-1)));
        await OkAsync(client, "report_feedback", Problem());
    }
}
