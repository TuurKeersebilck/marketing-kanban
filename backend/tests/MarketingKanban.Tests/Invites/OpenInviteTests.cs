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

    // Disabling the person who sent them (#233)

    private Task<HttpResponseMessage> DisableAsync(User user, object? body) => As(_admin).PostAsJsonAsync($"/api/users/{user.Id}/disable", body);

    private async Task LeadInvitesAsync(params string[] emails)
    {
        foreach (var email in emails)
            Assert.Equal(HttpStatusCode.OK, (await As(_lead).PostAsJsonAsync($"/api/boards/{_mkt.Id}/invites", new { email, role = "Member" })).StatusCode);
    }

    private async Task<List<string>> InvitedAsync() => await NewContext().Invites.OrderBy(i => i.Email).Select(i => i.Email).ToListAsync();

    [Fact]
    public async Task Disabling_someone_can_withdraw_the_invites_they_sent_that_still_work()
    {
        await SetUpAsync();
        await LeadInvitesAsync("expired@example.test");
        await ExpireAsync();
        await LeadInvitesAsync("accepted@example.test", "again@example.test", "new@example.test", "other@example.test");
        await AcceptAsync(await TokenFromMailAsync("accepted@example.test", "invite"));
        var again = (await NewContext().Invites.SingleAsync(i => i.Email == "again@example.test")).Id;
        Assert.Equal(HttpStatusCode.OK, (await As(_admin).PostAsync($"/api/invites/{again}/resend", null)).StatusCode); // the admin's now
        await InviteAsync("admins@example.test", (_mkt, "Member"));
        // The page picks them out by who sent them, not by a name that two people can have.
        var listed = (await Json(await As(_admin).GetAsync("/api/invites"))).EnumerateArray();
        Assert.Equal(["expired@example.test", "new@example.test", "other@example.test"],
            listed.Where(i => i.GetProperty("invitedById").GetGuid() == _lead.Id).Select(i => i.GetProperty("email").GetString()).Order());

        var response = await DisableAsync(_lead, new { withdrawInvites = true });

        Assert.True((await Json(response)).GetProperty("isDisabled").GetBoolean());
        Assert.Equal(["accepted@example.test", "admins@example.test", "again@example.test", "expired@example.test"], await InvitedAsync());
        Assert.Equal("INVITE_INVALID", await Code(await AcceptAsync(await TokenFromMailAsync("new@example.test", "invite"))));
        Assert.Equal(HttpStatusCode.OK, (await AcceptAsync(await TokenFromMailAsync("again@example.test", "invite"))).StatusCode);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("{}")]
    [InlineData("""{"withdrawInvites":false}""")]
    public async Task Disabling_leaves_the_invites_when_nobody_chose_to_withdraw_them(string? body)
    {
        await SetUpAsync();
        await LeadInvitesAsync("new@example.test");

        // Without a body is also how a tab that was open during the update still asks it.
        var response = await As(_admin).PostAsync($"/api/users/{_lead.Id}/disable", body is null ? null : new StringContent(body, System.Text.Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True((await NewContext().Users.SingleAsync(u => u.Id == _lead.Id)).IsDisabled);
        Assert.Equal(HttpStatusCode.OK, (await AcceptAsync(await TokenFromMailAsync("new@example.test", "invite"))).StatusCode);
    }

    [Fact]
    public async Task Withdrawing_also_happens_when_another_admin_disabled_them_first()
    {
        await SetUpAsync();
        await LeadInvitesAsync("new@example.test");
        await DisableAsync(_lead, null);

        Assert.Equal(HttpStatusCode.OK, (await DisableAsync(_lead, new { withdrawInvites = true })).StatusCode);

        Assert.Empty(await InvitedAsync());
        Assert.True((await NewContext().Users.SingleAsync(u => u.Id == _lead.Id)).IsDisabled);
    }

    [Fact]
    public async Task A_refused_disable_withdraws_nothing()
    {
        await SetUpAsync();
        await InviteAsync("admins@example.test");
        await LeadInvitesAsync("new@example.test");

        Assert.Equal("CANNOT_DISABLE_SELF", await Code(await DisableAsync(_admin, new { withdrawInvites = true })));
        Assert.Equal(HttpStatusCode.Forbidden, (await As(_lead).PostAsJsonAsync($"/api/users/{_admin.Id}/disable", new { withdrawInvites = true })).StatusCode);

        Assert.Equal(["admins@example.test", "new@example.test"], await InvitedAsync());
    }

    [Fact]
    public async Task An_invite_they_are_sending_at_that_moment_is_withdrawn_too()
    {
        await SetUpAsync();
        await LeadInvitesAsync("before@example.test");

        // What sending does: hold on to the own account, then add the invite. Disabling waits for it.
        var response = await WhileWaitingAsync(
            db => db.Database.ExecuteSqlAsync($"""SELECT 1 FROM "Users" WHERE "Id" = {_lead.Id} FOR SHARE"""),
            () => DisableAsync(_lead, new { withdrawInvites = true }),
            async db =>
            {
                db.Invites.Add(new Invite { Id = Guid.NewGuid(), Email = "during@example.test", NormalizedEmail = "DURING@EXAMPLE.TEST", InvitedByUserId = _lead.Id, TokenHash = "x", CreatedAt = DateTimeOffset.UtcNow, ExpiresAt = DateTimeOffset.UtcNow.AddDays(7) });
                await db.SaveChangesAsync();
            });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Empty(await InvitedAsync());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_invite_that_starts_while_they_are_disabled_is_refused(bool resend)
    {
        await SetUpAsync();
        await InviteAsync("open@example.test");
        var id = (await NewContext().Invites.SingleAsync()).Id;
        var second = await TestUsers.AddAsync(Db, "second@example.test", WorkspaceRole.Admin);
        var before = await NewContext().EmailMessages.CountAsync();

        // Past the sign-in check, then waiting for the account that is being disabled.
        var response = await WhileWaitingAsync(
            db => db.Users.Where(u => u.Id == second.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.IsDisabled, true)),
            () => resend ? As(second).PostAsync($"/api/invites/{id}/resend", null) : As(second).PostAsJsonAsync("/api/invites", new { email = "late@example.test" }),
            _ => Task.CompletedTask);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(["open@example.test"], await InvitedAsync());
        Assert.Equal(before, await NewContext().EmailMessages.CountAsync());
    }

    [Fact]
    public async Task An_invite_accepted_at_that_moment_is_an_account_and_stays_one()
    {
        await SetUpAsync();
        await LeadInvitesAsync("new@example.test", "other@example.test");

        // What accepting does: the lock on the address, then the claim.
        var response = await WhileWaitingAsync(
            db => db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({"invite:NEW@EXAMPLE.TEST"}, 0))"),
            () => DisableAsync(_lead, new { withdrawInvites = true }),
            db => db.Invites.Where(i => i.Email == "new@example.test").ExecuteUpdateAsync(s => s.SetProperty(i => i.AcceptedAt, DateTimeOffset.UtcNow)));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(["new@example.test"], await InvitedAsync());
    }
}
