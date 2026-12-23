using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;
using MarketingKanban.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace MarketingKanban.Tests.Invites;

/// <summary>Seeing, changing, resending and withdrawing invites nobody accepted yet (#199).</summary>
[Collection(DatabaseCollection.Name)]
public class OpenInviteTests(PostgresFixture fixture) : EmailLinkTestBase(fixture)
{
    private User _admin = null!, _lead = null!;
    private Board _mkt = null!, _hr = null!;

    private async Task SetUpAsync()
    {
        _admin = await TestUsers.AddAsync(Db, "admin@example.test", WorkspaceRole.Admin);
        _lead = await TestUsers.AddAsync(Db, "lead@example.test");
        _mkt = await AddBoardAsync("MKT", (_lead, BoardRole.Admin));
        _hr = await AddBoardAsync("HR");
    }

    private static object Access(string role, params (Board Board, string Role)[] boards) =>
        new { workspaceRole = role, boards = boards.Select(b => new { boardId = b.Board.Id, role = b.Role }) };

    private async Task<Guid> InviteAsync(string email, params (Board Board, string Role)[] boards)
    {
        var response = await As(_admin).PostAsJsonAsync("/api/invites", new { email, boards = boards.Select(b => new { boardId = b.Board.Id, role = b.Role }) });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await NewContext().Invites.SingleAsync(i => i.Email == email)).Id;
    }

    private Task<HttpResponseMessage> AcceptAsync(string token) =>
        Anonymous().PostAsJsonAsync("/api/invites/accept", new { token, displayName = "New", password = "a good long password" });

    private Task ExpireAsync() => Db.Invites.ExecuteUpdateAsync(s => s.SetProperty(i => i.ExpiresAt, DateTimeOffset.UtcNow.AddSeconds(-1)));

    [Fact]
    public async Task Lists_open_and_expired_invites_but_not_accepted_or_withdrawn_ones()
    {
        await SetUpAsync();
        await InviteAsync("old@example.test");
        await ExpireAsync();
        await InviteAsync("done@example.test");
        await AcceptAsync(await TokenFromMailAsync("done@example.test", "invite"));
        var gone = await InviteAsync("gone@example.test");
        await As(_admin).DeleteAsync($"/api/invites/{gone}");
        await InviteAsync("open@example.test", (_mkt, "Admin"), (_hr, "Member"));

        var list = (await Json(await As(_admin).GetAsync("/api/invites"))).EnumerateArray().ToList();

        Assert.Equal(["old@example.test", "open@example.test"], list.Select(i => i.GetProperty("email").GetString()));
        var open = list[1];
        Assert.Equal(_admin.DisplayName, open.GetProperty("invitedBy").GetString());
        Assert.Equal(["HR board Member", "MKT board Admin"], open.GetProperty("boards").EnumerateArray().Select(b => $"{b.GetProperty("name")} {b.GetProperty("role")}"));
        Assert.DoesNotContain("token", open.GetRawText(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Changing_keeps_the_link_and_the_time_left_and_mails_nobody()
    {
        await SetUpAsync();
        var id = await InviteAsync("new@example.test", (_mkt, "Admin"));
        var token = await TokenFromMailAsync("new@example.test", "invite");
        var before = await NewContext().Invites.SingleAsync();

        var changed = await As(_admin).PutAsJsonAsync($"/api/invites/{id}", await ChangeAsync(id, "Member", (_hr, "Admin")));

        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        var after = await NewContext().Invites.SingleAsync();
        Assert.Equal((before.TokenHash, before.ExpiresAt), (after.TokenHash, after.ExpiresAt));
        Assert.Equal(1, await NewContext().EmailMessages.CountAsync());
        Assert.Equal(HttpStatusCode.OK, (await AcceptAsync(token)).StatusCode);
        var member = await NewContext().BoardMembers.SingleAsync(m => m.User.Email == "new@example.test");
        Assert.Equal((_hr.Id, BoardRole.Admin), (member.BoardId, member.Role));
    }

    [Fact]
    public async Task A_change_based_on_an_old_list_is_refused()
    {
        await SetUpAsync();
        var id = await InviteAsync("new@example.test", (_hr, "Member"));
        var stale = await ChangeAsync(id, "Member", (_hr, "Admin"));
        // Meanwhile a Board Admin adds their board, and later takes it off again.
        await As(_lead).PostAsJsonAsync($"/api/boards/{_mkt.Id}/invites", new { email = "new@example.test", role = "Member" });

        var refused = await As(_admin).PutAsJsonAsync($"/api/invites/{id}", stale);

        Assert.Equal("INVITE_CHANGED", await Code(refused));
        Assert.Equal(2, await NewContext().InviteBoards.CountAsync());
        var withBoth = await ChangeAsync(id, "Member", (_hr, "Member"), (_mkt, "Member"));
        await As(_lead).DeleteAsync($"/api/boards/{_mkt.Id}/invites/{id}");
        Assert.Equal("INVITE_CHANGED", await Code(await As(_admin).PutAsJsonAsync($"/api/invites/{id}", withBoth)));
        Assert.Equal(_hr.Id, (await NewContext().InviteBoards.SingleAsync()).BoardId);
    }

    /// <summary>A change as the dialog sends it: with the version of the invite as it is listed now.</summary>
    private async Task<object> ChangeAsync(Guid id, string role, params (Board Board, string Role)[] boards)
    {
        var list = (await Json(await As(_admin).GetAsync("/api/invites"))).EnumerateArray();
        var version = list.Single(i => i.GetProperty("id").GetGuid() == id).GetProperty("version").GetString();
        return new { version, workspaceRole = role, boards = boards.Select(b => new { boardId = b.Board.Id, role = b.Role }) };
    }

    [Fact]
    public async Task Resending_gives_a_new_link_and_seven_days_also_after_it_expired()
    {
        await SetUpAsync();
        var id = await InviteAsync("new@example.test", (_mkt, "Member"));
        var old = await TokenFromMailAsync("new@example.test", "invite");
        await ExpireAsync();
        await Task.Delay(10);

        Assert.Equal(HttpStatusCode.OK, (await As(_admin).PostAsync($"/api/invites/{id}/resend", null)).StatusCode);

        Assert.True((await NewContext().Invites.SingleAsync()).ExpiresAt > DateTimeOffset.UtcNow.AddDays(6.9));
        Assert.Equal("INVITE_INVALID", await Code(await AcceptAsync(old)));
        Assert.Equal(HttpStatusCode.OK, (await AcceptAsync(await TokenFromMailAsync("new@example.test", "invite"))).StatusCode);
        Assert.True(await NewContext().BoardMembers.AnyAsync(m => m.User.Email == "new@example.test" && m.BoardId == _mkt.Id));
    }

    [Fact]
    public async Task A_withdrawn_link_stops_at_once_and_the_person_can_be_invited_again()
    {
        await SetUpAsync();
        var id = await InviteAsync("new@example.test", (_mkt, "Member"));
        var token = await TokenFromMailAsync("new@example.test", "invite");

        Assert.Equal(HttpStatusCode.NoContent, (await As(_admin).DeleteAsync($"/api/invites/{id}")).StatusCode);

        Assert.Equal("INVITE_INVALID", await Code(await AcceptAsync(token)));
        await InviteAsync("new@example.test");
    }

    [Fact]
    public async Task Nothing_can_be_done_with_an_accepted_or_unknown_invite()
    {
        await SetUpAsync();
        var accepted = await InviteAsync("new@example.test", (_mkt, "Member"));
        await AcceptAsync(await TokenFromMailAsync("new@example.test", "invite"));
        foreach (var id in new[] { accepted, Guid.NewGuid() })
            foreach (var response in new[]
            {
                await As(_admin).PutAsJsonAsync($"/api/invites/{id}", new { version = "x", workspaceRole = "Admin", boards = Array.Empty<object>() }),
                await As(_admin).PostAsync($"/api/invites/{id}/resend", null),
                await As(_admin).DeleteAsync($"/api/invites/{id}"),
                await As(_lead).DeleteAsync($"/api/boards/{_mkt.Id}/invites/{id}"),
            })
            {
                Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
                Assert.Equal("INVITE_NOT_FOUND", await Code(response));
            }
        Assert.Equal(1, await NewContext().EmailMessages.CountAsync());
    }

    [Fact]
    public async Task A_board_admin_sees_only_their_own_board_and_nothing_of_the_rest()
    {
        await SetUpAsync();
        await InviteAsync("both@example.test", (_mkt, "Member"), (_hr, "Admin"));
        var other = await InviteAsync("other@example.test", (_hr, "Member"));

        var raw = await (await As(_lead).GetAsync($"/api/boards/{_mkt.Id}/invites")).Content.ReadAsStringAsync();

        var only = Assert.Single(JsonDocument.Parse(raw).RootElement.EnumerateArray());
        Assert.Equal(["id", "email", "role", "expiresAt"], only.EnumerateObject().Select(p => p.Name));
        Assert.Equal("both@example.test", only.GetProperty("email").GetString());
        Assert.Equal("Member", only.GetProperty("role").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await As(_lead).GetAsync($"/api/boards/{_hr.Id}/invites")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await As(_lead).DeleteAsync($"/api/boards/{_hr.Id}/invites/{other}")).StatusCode);
        // Through their own board, someone else's invite looks like one that doesn't exist.
        Assert.Equal("INVITE_NOT_FOUND", await Code(await As(_lead).DeleteAsync($"/api/boards/{_mkt.Id}/invites/{other}")));
        Assert.Equal(HttpStatusCode.Forbidden, (await As(_lead).GetAsync("/api/invites")).StatusCode);
        Assert.Equal(3, await NewContext().InviteBoards.CountAsync());
    }

    [Fact]
    public async Task A_board_member_sees_no_invites()
    {
        await SetUpAsync();
        var member = await TestUsers.AddAsync(Db, "member@example.test");
        Db.BoardMembers.Add(new BoardMember { BoardId = _mkt.Id, UserId = member.Id, Role = BoardRole.Member, AddedAt = DateTimeOffset.UtcNow });
        await Db.SaveChangesAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await As(member).GetAsync($"/api/boards/{_mkt.Id}/invites")).StatusCode);
    }

    [Theory]
    [InlineData(true)] // an admin invited them, so the invite stands without boards
    [InlineData(false)] // the board admin did: nothing is left
    public async Task Withdrawing_from_a_board_keeps_what_others_gave(bool byAdmin)
    {
        await SetUpAsync();
        if (byAdmin)
            await InviteAsync("new@example.test", (_hr, "Admin"));
        await As(_lead).PostAsJsonAsync($"/api/boards/{_mkt.Id}/invites", new { email = "new@example.test", role = "Member" });
        var id = (await NewContext().Invites.SingleAsync()).Id;

        Assert.Equal(HttpStatusCode.NoContent, (await As(_lead).DeleteAsync($"/api/boards/{_mkt.Id}/invites/{id}")).StatusCode);

        if (byAdmin)
            Assert.Equal(_hr.Id, (await NewContext().InviteBoards.SingleAsync()).BoardId);
        else
            Assert.False(await NewContext().Invites.AnyAsync());
    }

    [Fact]
    public async Task An_invite_from_settings_survives_a_board_admin_taking_their_board_off()
    {
        await SetUpAsync();
        var id = await InviteAsync("new@example.test");
        await As(_lead).PostAsJsonAsync($"/api/boards/{_mkt.Id}/invites", new { email = "new@example.test", role = "Member" });
        await As(_lead).DeleteAsync($"/api/boards/{_mkt.Id}/invites/{id}");

        Assert.True(await NewContext().Invites.AnyAsync(i => i.Id == id));
        Assert.Equal(HttpStatusCode.OK, (await AcceptAsync(await TokenFromMailAsync("new@example.test", "invite"))).StatusCode);
    }
}
