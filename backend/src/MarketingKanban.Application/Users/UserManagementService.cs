using MarketingKanban.Application.Abstractions;
using MarketingKanban.Application.Calendars;
using MarketingKanban.Application.Auth;
using MarketingKanban.Application.Authorization;
using MarketingKanban.Application.Boards;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Exceptions;
using Microsoft.EntityFrameworkCore;

namespace MarketingKanban.Application.Users;

public sealed record UserBoardDto(Guid Id, string Name, BoardRole Role);

public sealed record UserDto(
    Guid Id,
    string DisplayName,
    string Email,
    WorkspaceRole WorkspaceRole,
    bool IsDisabled,
    IReadOnlyList<UserBoardDto> Boards,
    DateTimeOffset CreatedAt,
    /// <summary>The profile picture (#139), null for initials.</summary>
    string? AvatarUrl);

/// <summary>
/// Settings → Users, for Workspace Admins: list everyone, change workspace roles, disable and enable.
/// There must always be one enabled user who can manage users (a Workspace Admin), or nobody could
/// manage the workspace again. Who that is comes from the permission table, not a role name.
/// </summary>
public sealed class UserManagementService(IAppDbContext db, IAccessService access, ICurrentUser currentUser,
    TimeProvider time, Realtime.IBoardEvents events, Invites.InviteService invites)
{
    public async Task<IReadOnlyList<UserDto>> ListAsync(CancellationToken ct)
    {
        await access.RequireAsync(Permission.WorkspaceManageUsers, ct);
        // Enabled first. Ordered before the projection: EF can't order by a record's constructor argument.
        return await Project(db.Users.AsNoTracking().Where(u => u.ErasedAt == null)
                .OrderBy(u => u.IsDisabled).ThenBy(u => u.DisplayName).ThenBy(u => u.Email))
            .ToListAsync(ct);
    }

    public async Task<UserDto> ChangeRoleAsync(Guid userId, WorkspaceRole role, CancellationToken ct)
    {
        await access.RequireAsync(Permission.WorkspaceManageUsers, ct);
        // The JSON enum converter also accepts numbers, so {"role": 99} would bind.
        if (!Enum.IsDefined(role))
            throw new ValidationException("VALIDATION_FAILED", "Some fields are invalid.",
                new Dictionary<string, string[]> { ["role"] = ["Choose Admin or Member."] });
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var user = await db.Users.SingleOrDefaultAsync(u => u.Id == userId && u.ErasedAt == null, ct) ?? throw UserNotFound();

        if (user.WorkspaceRole == role)
            return await GetAsync(userId, ct);
        if (!ManagerRoles.Contains(role))
            await EnsureAnotherActiveManagerAsync(user.Id, ct);

        var sawEveryBoard = SeesEveryBoard(user.WorkspaceRole);
        user.WorkspaceRole = role;
        await db.SaveChangesAsync(ct);
        List<Guid> others = []; // the boards they come to see, or no longer see
        if (sawEveryBoard != SeesEveryBoard(role))
        {
            // All boards are locked first (the lock assigning and removing a member take), then who is on them is read.
            await db.Boards.ExecuteUpdateAsync(s => s.SetProperty(b => b.Name, b => b.Name), ct);
            others = await db.Boards.Where(b => !b.Members.Any(m => m.UserId == userId)).Select(b => b.Id).ToListAsync(ct);
            if (sawEveryBoard)
            {
                // Gone for them, as if they were taken off (#221).
                await BoardLeaver.UnassignAsync(db, others, user, currentUser.UserId!.Value, time.GetUtcNow(), logged: false, ct);
                await db.SaveChangesAsync(ct);
            }
        }
        await tx.CommitAsync(ct);
        await events.AccessChangedAsync(userId, ct); // a demoted or disabled user leaves boards they no longer see
        foreach (var boardId in others)
            await events.BoardChangedAsync(boardId, CancellationToken.None); // who can be assigned there, and their assignee spots
        return await GetAsync(userId, ct);
    }

    /// <summary>
    /// Disabled users can't sign in (their sessions end now), get no email and can't be picked, but stay on old
    /// assignments. The invites they sent keep working, they may still be wanted, unless the admin chose to withdraw them (#233).
    /// </summary>
    public Task<UserDto> DisableAsync(Guid userId, bool withdrawInvites, CancellationToken ct) => SetDisabledAsync(userId, true, withdrawInvites, ct);

    public Task<UserDto> EnableAsync(Guid userId, CancellationToken ct) => SetDisabledAsync(userId, false, false, ct);

    private async Task<UserDto> SetDisabledAsync(Guid userId, bool disabled, bool withdrawInvites, CancellationToken ct)
    {
        await access.RequireAsync(Permission.WorkspaceManageUsers, ct);
        if (disabled && userId == currentUser.UserId)
            throw new ConflictException("CANNOT_DISABLE_SELF", "You can't disable your own account.");

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var user = await db.Users.SingleOrDefaultAsync(u => u.Id == userId && u.ErasedAt == null, ct) ?? throw UserNotFound();

        if (user.IsDisabled == disabled)
        {
            // Another admin just disabled them: this one still chose to withdraw.
            if (withdrawInvites)
                await invites.WithdrawSentByAsync(userId, ct);
            await tx.CommitAsync(ct);
            return await GetAsync(userId, ct);
        }
        if (disabled)
        {
            await EnsureAnotherActiveManagerAsync(user.Id, ct);
            await db.HoldAccountAsync(user.Id, ct);
            // Requests already check IsDisabled; deleting the rows makes the sign-out explicit and final.
            await db.UserSessions.Where(s => s.UserId == user.Id).ExecuteDeleteAsync(ct);
            await db.McpConnections.Where(c => c.UserId == user.Id).ExecuteDeleteAsync(ct); // connected AI assistants too (#156)
            await db.EndCalendarFeedAsync(user.Id, ct);
        }

        user.IsDisabled = disabled;
        await db.SaveChangesAsync(ct);
        // After the save: that waits for an invite they are sending right now, and lets no new one start.
        if (withdrawInvites)
            await invites.WithdrawSentByAsync(userId, ct);
        await tx.CommitAsync(ct);
        await events.AccessChangedAsync(userId, ct); // a demoted or disabled user leaves boards they no longer see
        if (disabled)
            await events.SessionsEndedAsync(userId, CancellationToken.None);
        var seesAll = SeesEveryBoard(user.WorkspaceRole);
        var theirs = await db.Boards.Where(b => seesAll || b.Members.Any(m => m.UserId == userId)).Select(b => b.Id).ToListAsync(CancellationToken.None);
        foreach (var boardId in theirs)
            await events.BoardChangedAsync(boardId, CancellationToken.None); // who can be assigned there
        return await GetAsync(userId, ct);
    }

    private static bool SeesEveryBoard(WorkspaceRole role) => RolePermissions.Grants(role, null, Permission.BoardView);

    /// <summary>The workspace roles that can manage users (today: Admin), read from RolePermissions.</summary>
    private static readonly WorkspaceRole[] ManagerRoles = Enum.GetValues<WorkspaceRole>()
        .Where(r => RolePermissions.Grants(r, null, Permission.WorkspaceManageUsers)).ToArray();

    /// <summary>
    /// Refuses when taking <paramref name="userId"/> away would leave nobody enabled who can manage users.
    /// A no-op UPDATE locks every such row until the transaction ends, so two admins demoting or
    /// disabling each other at the same moment can't both pass: the second waits, then counts again
    /// without the first one's target.
    /// </summary>
    private async Task EnsureAnotherActiveManagerAsync(Guid userId, CancellationToken ct)
    {
        var activeManagers = db.Users.Where(u => ManagerRoles.Contains(u.WorkspaceRole) && !u.IsDisabled);
        await activeManagers.ExecuteUpdateAsync(s => s.SetProperty(u => u.WorkspaceRole, u => u.WorkspaceRole), ct);

        if (!await activeManagers.AnyAsync(u => u.Id != userId, ct))
            throw new ConflictException("LAST_ADMIN",
                "There must be at least one active Workspace Admin. Make someone else an admin first.");
    }

    private async Task<UserDto> GetAsync(Guid userId, CancellationToken ct) =>
        await Project(db.Users.AsNoTracking().Where(u => u.Id == userId)).SingleAsync(ct);

    private IQueryable<UserDto> Project(IQueryable<Domain.Entities.User> users) =>
        users.Select(u => new UserDto(
            u.Id,
            u.DisplayName,
            u.Email ?? "",
            u.WorkspaceRole,
            u.IsDisabled,
            db.BoardMembers.Where(m => m.UserId == u.Id).OrderBy(m => m.Board.Name)
                .Select(m => new UserBoardDto(m.BoardId, m.Board.Name, m.Role)).ToList(),
            u.CreatedAt,
            Domain.Entities.User.AvatarUrlOf(u.Id, u.HasAvatar, u.AvatarVersion)));

    internal static NotFoundException UserNotFound() => new("USER_NOT_FOUND", "User not found.");
}
