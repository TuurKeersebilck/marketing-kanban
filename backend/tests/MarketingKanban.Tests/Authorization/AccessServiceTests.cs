using MarketingKanban.Application.Abstractions;
using MarketingKanban.Application.Authorization;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;
using MarketingKanban.Domain.Exceptions;
using MarketingKanban.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace MarketingKanban.Tests.Authorization;

[Collection(DatabaseCollection.Name)]
public class AccessServiceTests(PostgresFixture fixture) : DatabaseTestBase(fixture)
{
    private sealed class FixedUser(Guid? id) : ICurrentUser
    {
        public Guid? UserId => id;
    }

    private AccessService AccessFor(Guid? userId) => new(NewContext(), new FixedUser(userId));

    private async Task<User> AddUserAsync(WorkspaceRole role = WorkspaceRole.Member, bool disabled = false)
    {
        var id = Guid.NewGuid();
        var user = new User
        {
            Id = id, UserName = $"{id}@example.test", Email = $"{id}@example.test",
            DisplayName = "Test user", WorkspaceRole = role, IsDisabled = disabled, CreatedAt = DateTimeOffset.UtcNow,
        };
        Db.Users.Add(user);
        await Db.SaveChangesAsync();
        return user;
    }

    private async Task<Board> AddBoardAsync(string prefix, bool archived = false, params (User User, BoardRole Role)[] members)
    {
        var board = new Board { Id = Guid.NewGuid(), Name = prefix, Prefix = prefix, IsArchived = archived, CreatedAt = DateTimeOffset.UtcNow };
        foreach (var (user, role) in members)
            board.Members.Add(new BoardMember { UserId = user.Id, Role = role, AddedAt = DateTimeOffset.UtcNow });
        Db.Boards.Add(board);
        await Db.SaveChangesAsync();
        return board;
    }

    [Fact]
    public async Task Member_can_work_on_their_own_board()
    {
        var user = await AddUserAsync();
        var board = await AddBoardAsync("MKT", members: (user, BoardRole.Member));
        var access = AccessFor(user.Id);

        await access.RequireAsync(Permission.TicketEdit, board.Id);

        Assert.Contains(Permission.TicketEdit, access.Granted);
    }

    [Fact]
    public async Task Another_board_looks_exactly_like_a_missing_board()
    {
        var user = await AddUserAsync();
        var otherBoard = await AddBoardAsync("SALES");
        var access = AccessFor(user.Id);

        var other = await Assert.ThrowsAsync<NotFoundException>(() => access.RequireAsync(Permission.BoardView, otherBoard.Id));
        var missing = await Assert.ThrowsAsync<NotFoundException>(() => access.RequireAsync(Permission.BoardView, Guid.NewGuid()));

        Assert.Equal("BOARD_NOT_FOUND", other.Code);
        Assert.Equal((missing.Code, missing.Message), (other.Code, other.Message));
        Assert.Empty(access.Granted);
    }

    [Fact]
    public async Task A_non_member_gets_404_even_for_permissions_no_member_has()
    {
        // Otherwise 403 vs 404 on BoardManage would reveal which board ids exist.
        var user = await AddUserAsync();
        var otherBoard = await AddBoardAsync("SALES");

        var ex = await Assert.ThrowsAsync<NotFoundException>(() => AccessFor(user.Id).RequireAsync(Permission.BoardManage, otherBoard.Id));
        Assert.Equal("BOARD_NOT_FOUND", ex.Code);
    }

    [Fact]
    public async Task Member_without_the_permission_gets_403_on_a_board_they_can_see()
    {
        var user = await AddUserAsync();
        var board = await AddBoardAsync("MKT", members: (user, BoardRole.Member));
        var access = AccessFor(user.Id);

        var ex = await Assert.ThrowsAsync<ForbiddenException>(() => access.RequireAsync(Permission.BoardManage, board.Id));

        Assert.Equal("FORBIDDEN", ex.Code);
        Assert.Empty(access.Granted);
    }

    [Fact]
    public async Task Board_admin_manages_only_their_own_board()
    {
        var user = await AddUserAsync();
        var own = await AddBoardAsync("MKT", members: (user, BoardRole.Admin));
        var memberOf = await AddBoardAsync("WEB", members: (user, BoardRole.Member));
        var access = AccessFor(user.Id);

        await access.RequireAsync(Permission.BoardInvite, own.Id);
        await Assert.ThrowsAsync<ForbiddenException>(() => access.RequireAsync(Permission.BoardInvite, memberOf.Id));
    }

    [Fact]
    public async Task Workspace_admin_has_every_board_permission_without_membership()
    {
        var admin = await AddUserAsync(WorkspaceRole.Admin);
        var board = await AddBoardAsync("MKT");
        var access = AccessFor(admin.Id);

        // Deleting a board exists only once it is archived (#172).
        foreach (var permission in Enum.GetValues<Permission>().Where(p => p.Scope() == PermissionScope.Board && p != Permission.BoardDelete))
            await access.RequireAsync(permission, board.Id);
    }

    [Fact]
    public async Task Only_workspace_admins_create_boards()
    {
        var admin = await AddUserAsync(WorkspaceRole.Admin);
        var member = await AddUserAsync();

        await AccessFor(admin.Id).RequireAsync(Permission.BoardCreate);
        var ex = await Assert.ThrowsAsync<ForbiddenException>(() => AccessFor(member.Id).RequireAsync(Permission.BoardCreate));
        Assert.Equal("FORBIDDEN", ex.Code);
    }

    [Fact]
    public async Task An_archived_board_can_be_viewed_and_restored_but_not_changed()
    {
        var admin = await AddUserAsync(WorkspaceRole.Admin);
        var member = await AddUserAsync();
        var board = await AddBoardAsync("OLD", archived: true, (member, BoardRole.Admin));

        await AccessFor(member.Id).RequireAsync(Permission.BoardView, board.Id);
        await Assert.ThrowsAsync<ForbiddenException>(() => AccessFor(member.Id).RequireAsync(Permission.TicketCreate, board.Id));
        await Assert.ThrowsAsync<ForbiddenException>(() => AccessFor(admin.Id).RequireAsync(Permission.TicketEdit, board.Id));
        await AccessFor(admin.Id).RequireAsync(Permission.BoardArchive, board.Id);
    }

    [Theory]
    [InlineData("anonymous")]
    [InlineData("unknown")]
    [InlineData("disabled")]
    public async Task No_usable_user_gets_401_and_has_nothing(string kind)
    {
        // A disabled admin with a still-valid token must lose access at once, not when the token expires.
        var disabledAdmin = await AddUserAsync(WorkspaceRole.Admin, disabled: true);
        var board = await AddBoardAsync("MKT", members: (disabledAdmin, BoardRole.Admin));
        Guid? id = kind switch { "anonymous" => null, "unknown" => Guid.NewGuid(), _ => disabledAdmin.Id };
        var access = AccessFor(id);

        var onBoard = await Assert.ThrowsAsync<UnauthorizedException>(() => access.RequireAsync(Permission.BoardView, board.Id));
        await Assert.ThrowsAsync<UnauthorizedException>(() => access.RequireAsync(Permission.BoardCreate));
        await Assert.ThrowsAsync<UnauthorizedException>(() => access.VisibleBoardsAsync());
        Assert.False(await access.HasAsync(Permission.BoardView, board.Id));
        Assert.Equal("UNAUTHORIZED", onBoard.Code);
    }

    [Fact]
    public async Task HasAsync_answers_without_throwing_and_isnt_a_check()
    {
        var user = await AddUserAsync();
        var board = await AddBoardAsync("MKT", members: (user, BoardRole.Member));
        var access = AccessFor(user.Id);

        Assert.True(await access.HasAsync(Permission.TicketCreate, board.Id));
        Assert.False(await access.HasAsync(Permission.BoardManage, board.Id));
        Assert.False(await access.HasAsync(Permission.BoardView, Guid.NewGuid()));
        Assert.False(await access.HasAsync(Permission.BoardCreate));
        Assert.Empty(access.Granted);
    }

    [Fact]
    public async Task Using_the_wrong_scope_is_a_programming_error()
    {
        var admin = await AddUserAsync(WorkspaceRole.Admin);
        var board = await AddBoardAsync("MKT");
        var access = AccessFor(admin.Id);

        await Assert.ThrowsAsync<ArgumentException>(() => access.RequireAsync(Permission.TicketEdit));
        await Assert.ThrowsAsync<ArgumentException>(() => access.RequireAsync(Permission.BoardCreate, board.Id));
        await Assert.ThrowsAsync<ArgumentException>(() => access.HasAsync(Permission.BoardCreate, board.Id));
    }

    [Fact]
    public async Task Visible_boards_agree_with_BoardView_for_every_caller()
    {
        var admin = await AddUserAsync(WorkspaceRole.Admin);
        var member = await AddUserAsync();
        var boardAdmin = await AddUserAsync();
        var outsider = await AddUserAsync();
        var boards = new[]
        {
            await AddBoardAsync("MKT", members: [(member, BoardRole.Member), (boardAdmin, BoardRole.Admin)]),
            await AddBoardAsync("WEB", members: (boardAdmin, BoardRole.Member)),
            await AddBoardAsync("OLD", archived: true, (member, BoardRole.Member)),
            await AddBoardAsync("HR"),
        };

        foreach (var (user, expected) in new[]
                 {
                     (admin, new[] { "HR", "MKT", "OLD", "WEB" }),
                     (member, new[] { "MKT", "OLD" }),
                     (boardAdmin, new[] { "MKT", "WEB" }),
                     (outsider, Array.Empty<string>()),
                 })
        {
            var access = AccessFor(user.Id);
            var visible = await (await access.VisibleBoardsAsync()).Select(b => b.Prefix).OrderBy(p => p).ToListAsync();
            Assert.Equal(expected, visible);

            foreach (var board in boards)
                Assert.Equal(visible.Contains(board.Prefix), await access.HasAsync(Permission.BoardView, board.Id));
        }
    }

    [Fact]
    public async Task The_user_and_each_board_are_loaded_once_per_request()
    {
        var user = await AddUserAsync();
        var board = await AddBoardAsync("MKT", members: (user, BoardRole.Member));
        var access = AccessFor(user.Id);
        await access.RequireAsync(Permission.TicketCreate, board.Id);

        // Change the data behind the cache: the same request keeps its first answer.
        await Db.BoardMembers.Where(m => m.BoardId == board.Id).ExecuteDeleteAsync();
        await Db.Users.Where(u => u.Id == user.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.IsDisabled, true));

        await access.RequireAsync(Permission.TicketEdit, board.Id);
        await Assert.ThrowsAsync<UnauthorizedException>(() => AccessFor(user.Id).RequireAsync(Permission.TicketEdit, board.Id));
    }

    [Fact]
    public async Task A_user_with_memberships_cant_be_deleted()
    {
        // Users are disabled, never deleted: the FK refuses a delete that would drop memberships silently.
        var user = await AddUserAsync();
        await AddBoardAsync("MKT", members: (user, BoardRole.Member));

        await Assert.ThrowsAsync<Npgsql.PostgresException>(() => NewContext().Users.Where(u => u.Id == user.Id).ExecuteDeleteAsync());
    }

    [Fact]
    public async Task Deleting_a_board_removes_its_memberships()
    {
        var user = await AddUserAsync();
        var board = await AddBoardAsync("MKT", members: (user, BoardRole.Member));

        await NewContext().Boards.Where(b => b.Id == board.Id).ExecuteDeleteAsync();

        Assert.False(await NewContext().BoardMembers.AnyAsync(m => m.BoardId == board.Id));
    }
}
