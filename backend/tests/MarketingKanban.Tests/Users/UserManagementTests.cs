using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;
using MarketingKanban.Tests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;

namespace MarketingKanban.Tests.Users;

[Collection(DatabaseCollection.Name)]
public class UserManagementTests(PostgresFixture fixture) : DatabaseTestBase(fixture)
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

    private static Task<HttpResponseMessage> SetRole(HttpClient client, User target, WorkspaceRole role) =>
        client.PutAsJsonAsync($"/api/users/{target.Id}/role", new { role = role.ToString() });

    private async Task<User> Reload(User user) => await NewContext().Users.SingleAsync(u => u.Id == user.Id);

    [Fact]
    public async Task An_admin_sees_everyone_with_their_boards_and_status()
    {
        var admin = await TestUsers.AddAsync(Db, "admin@example.test", WorkspaceRole.Admin);
        var member = await TestUsers.AddAsync(Db, "member@example.test");
        await TestUsers.AddAsync(Db, "gone@example.test", disabled: true);
        var board = new Board { Id = Guid.NewGuid(), Name = "Social", Prefix = "SOC", CreatedAt = DateTimeOffset.UtcNow };
        Db.Boards.Add(board);
        Db.BoardMembers.Add(new BoardMember { BoardId = board.Id, UserId = member.Id, Role = BoardRole.Admin });
        await Db.SaveChangesAsync();

        var response = await As(admin).GetAsync("/api/users");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var users = (await Json(response)).EnumerateArray().ToList();
        // Enabled first, then by name.
        Assert.Equal(["admin@example.test", "member@example.test", "gone@example.test"],
            users.Select(u => u.GetProperty("email").GetString()));
        Assert.True(users[2].GetProperty("isDisabled").GetBoolean());
        var boards = users[1].GetProperty("boards").EnumerateArray().Single();
        Assert.Equal("Social", boards.GetProperty("name").GetString());
        Assert.Equal("Admin", boards.GetProperty("role").GetString());
        Assert.Equal("Member", users[1].GetProperty("workspaceRole").GetString());
    }

    [Fact]
    public async Task A_member_cant_list_or_change_users()
    {
        var member = await TestUsers.AddAsync(Db, "member@example.test");
        var other = await TestUsers.AddAsync(Db, "other@example.test");

        var list = await As(member).GetAsync("/api/users");
        var promote = await SetRole(As(member), member, WorkspaceRole.Admin);
        var disable = await As(member).PostAsync($"/api/users/{other.Id}/disable", null);

        Assert.Equal(HttpStatusCode.Forbidden, list.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, promote.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, disable.StatusCode);
        Assert.Equal(WorkspaceRole.Member, (await Reload(member)).WorkspaceRole);
        Assert.False((await Reload(other)).IsDisabled);
    }

    [Fact]
    public async Task An_admin_promotes_and_demotes()
    {
        var admin = await TestUsers.AddAsync(Db, "admin@example.test", WorkspaceRole.Admin);
        var member = await TestUsers.AddAsync(Db, "member@example.test");

        var promote = await SetRole(As(admin), member, WorkspaceRole.Admin);
        Assert.Equal(HttpStatusCode.OK, promote.StatusCode);
        Assert.Equal("Admin", (await Json(promote)).GetProperty("workspaceRole").GetString());

        var demote = await SetRole(As(admin), member, WorkspaceRole.Member);
        Assert.Equal(HttpStatusCode.OK, demote.StatusCode);
        Assert.Equal(WorkspaceRole.Member, (await Reload(member)).WorkspaceRole);
    }

    [Fact]
    public async Task The_last_active_admin_cant_be_demoted()
    {
        var admin = await TestUsers.AddAsync(Db, "admin@example.test", WorkspaceRole.Admin);
        // A disabled admin doesn't count: they can't manage anything.
        await TestUsers.AddAsync(Db, "old-admin@example.test", WorkspaceRole.Admin, disabled: true);

        var response = await SetRole(As(admin), admin, WorkspaceRole.Member);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("LAST_ADMIN", await Code(response));
        Assert.Equal(WorkspaceRole.Admin, (await Reload(admin)).WorkspaceRole);
    }

    [Fact]
    public async Task An_admin_can_step_down_when_another_admin_remains()
    {
        var admin = await TestUsers.AddAsync(Db, "admin@example.test", WorkspaceRole.Admin);
        await TestUsers.AddAsync(Db, "second@example.test", WorkspaceRole.Admin);

        var response = await SetRole(As(admin), admin, WorkspaceRole.Member);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(WorkspaceRole.Member, (await Reload(admin)).WorkspaceRole);
    }

    [Fact]
    public async Task Two_admins_demoting_each_other_at_once_leave_one_admin()
    {
        // Without the row lock both requests see the other admin still there and both succeed.
        for (var round = 0; round < 5; round++)
        {
            await NewContext().Users.ExecuteDeleteAsync();
            var a = await TestUsers.AddAsync(NewContext(), $"a{round}@example.test", WorkspaceRole.Admin);
            var b = await TestUsers.AddAsync(NewContext(), $"b{round}@example.test", WorkspaceRole.Admin);

            var responses = await Task.WhenAll(
                SetRole(As(a), b, WorkspaceRole.Member),
                SetRole(As(b), a, WorkspaceRole.Member));

            var admins = await NewContext().Users.CountAsync(u => u.WorkspaceRole == WorkspaceRole.Admin);
            Assert.Equal(1, admins);
            Assert.Single(responses, r => r.StatusCode == HttpStatusCode.OK);
            Assert.Single(responses, r => r.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.Forbidden);
        }
    }

    [Fact]
    public async Task Disabling_ends_sessions_and_enabling_restores_access()
    {
        var admin = await TestUsers.AddAsync(Db, "admin@example.test", WorkspaceRole.Admin);
        var member = await TestUsers.AddAsync(Db, "member@example.test");
        Db.UserSessions.Add(new UserSession { Id = Guid.NewGuid(), UserId = member.Id, CreatedAt = DateTimeOffset.UtcNow, LastSeenAt = DateTimeOffset.UtcNow });
        await Db.SaveChangesAsync();

        var disable = await As(admin).PostAsync($"/api/users/{member.Id}/disable", null);

        Assert.Equal(HttpStatusCode.OK, disable.StatusCode);
        Assert.True((await Json(disable)).GetProperty("isDisabled").GetBoolean());
        Assert.False(await NewContext().UserSessions.AnyAsync(s => s.UserId == member.Id));
        Assert.Equal(HttpStatusCode.Unauthorized, (await As(member).GetAsync("/api/auth/me")).StatusCode);

        var enable = await As(admin).PostAsync($"/api/users/{member.Id}/enable", null);

        Assert.Equal(HttpStatusCode.OK, enable.StatusCode);
        Assert.False((await Reload(member)).IsDisabled);
        Assert.Equal(HttpStatusCode.OK, (await As(member).GetAsync("/api/auth/me")).StatusCode);
    }

    [Fact]
    public async Task Disabling_another_admin_keeps_their_role_and_board_memberships()
    {
        var admin = await TestUsers.AddAsync(Db, "admin@example.test", WorkspaceRole.Admin);
        var other = await TestUsers.AddAsync(Db, "other@example.test", WorkspaceRole.Admin);
        var board = new Board { Id = Guid.NewGuid(), Name = "Social", Prefix = "SOC", CreatedAt = DateTimeOffset.UtcNow };
        Db.Boards.Add(board);
        Db.BoardMembers.Add(new BoardMember { BoardId = board.Id, UserId = other.Id });
        await Db.SaveChangesAsync();

        var response = await As(admin).PostAsync($"/api/users/{other.Id}/disable", null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var reloaded = await Reload(other);
        Assert.True(reloaded.IsDisabled);
        Assert.Equal(WorkspaceRole.Admin, reloaded.WorkspaceRole);
        Assert.True(await NewContext().BoardMembers.AnyAsync(m => m.UserId == other.Id));
    }

    [Fact]
    public async Task An_admin_cant_disable_themselves()
    {
        var admin = await TestUsers.AddAsync(Db, "admin@example.test", WorkspaceRole.Admin);
        await TestUsers.AddAsync(Db, "second@example.test", WorkspaceRole.Admin);

        var response = await As(admin).PostAsync($"/api/users/{admin.Id}/disable", null);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("CANNOT_DISABLE_SELF", await Code(response));
        Assert.False((await Reload(admin)).IsDisabled);
    }

    [Fact]
    public async Task An_unknown_user_is_404()
    {
        var admin = await TestUsers.AddAsync(Db, "admin@example.test", WorkspaceRole.Admin);

        var role = await As(admin).PutAsJsonAsync($"/api/users/{Guid.NewGuid()}/role", new { role = "Admin" });
        var disable = await As(admin).PostAsync($"/api/users/{Guid.NewGuid()}/disable", null);

        Assert.Equal(HttpStatusCode.NotFound, role.StatusCode);
        Assert.Equal("USER_NOT_FOUND", await Code(role));
        Assert.Equal(HttpStatusCode.NotFound, disable.StatusCode);
    }

    [Fact]
    public async Task A_role_number_that_isnt_a_role_is_refused()
    {
        var admin = await TestUsers.AddAsync(Db, "admin@example.test", WorkspaceRole.Admin);
        var member = await TestUsers.AddAsync(Db, "member@example.test");

        var response = await As(admin).PutAsJsonAsync($"/api/users/{member.Id}/role", new { role = 99 });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("VALIDATION_FAILED", await Code(response));
        Assert.Equal(WorkspaceRole.Member, NewContext().Users.Single(u => u.Id == member.Id).WorkspaceRole);
    }

    [Fact]
    public async Task A_missing_role_is_a_validation_error()
    {
        var admin = await TestUsers.AddAsync(Db, "admin@example.test", WorkspaceRole.Admin);

        var response = await As(admin).PutAsJsonAsync($"/api/users/{admin.Id}/role", new { });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}
