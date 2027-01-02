using MarketingKanban.Application.Abstractions;
using MarketingKanban.Application.Authorization;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;
using MarketingKanban.Domain.Exceptions;
using Microsoft.EntityFrameworkCore;

namespace MarketingKanban.Application.Boards;

/// <summary><paramref name="AvatarUrl"/>: the profile picture (#139), null for initials.</summary>
public sealed record BoardMemberDto(Guid UserId, string DisplayName, string Email, BoardRole Role, bool IsDisabled, DateTimeOffset AddedAt, string? AvatarUrl);

public sealed record UserLookupDto(Guid Id, string DisplayName, string Email);

/// <summary>
/// Board settings → Members: list, change role, remove. Adding goes through
/// <c>InviteService.InviteToBoardAsync</c> (an existing account is added, an unknown email invited).
/// A board always keeps a Board Admin, except when a Workspace Admin (who can manage every board
/// anyway) takes the last one away.
/// </summary>
public sealed class BoardMemberService(IAppDbContext db, IAccessService access, ICurrentUser currentUser, TimeProvider time,
    Activity.BoardLog log, Realtime.IBoardEvents events)
{
    public const int LookupLimit = 20;

    /// <summary>Everyone on the board can see who else is on it (assignees come from here).</summary>
    public async Task<IReadOnlyList<BoardMemberDto>> ListAsync(Guid boardId, CancellationToken ct)
    {
        await access.RequireAsync(Permission.BoardView, boardId, ct);
        return await db.BoardMembers.AsNoTracking()
            .Where(m => m.BoardId == boardId)
            .OrderBy(m => m.User.IsDisabled).ThenBy(m => m.User.DisplayName).ThenBy(m => m.User.Email)
            .Select(m => new BoardMemberDto(m.UserId, m.User.DisplayName, m.User.Email!, m.Role, m.User.IsDisabled, m.AddedAt,
                User.AvatarUrlOf(m.UserId, m.User.HasAvatar, m.User.AvatarVersion)))
            .ToListAsync(ct);
    }

    public async Task<BoardMemberDto> ChangeRoleAsync(Guid boardId, Guid userId, BoardRole role, CancellationToken ct)
    {
        await access.RequireAsync(Permission.BoardManageMembers, boardId, ct);
        EnsureDefined(role);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.LockBoardAsync(boardId, ct);
        var member = await db.BoardMembers.Include(m => m.User).SingleOrDefaultAsync(m => m.BoardId == boardId && m.UserId == userId, ct)
                     ?? throw MemberNotFound();
        if (member.Role != role)
        {
            if (ManagerRoles.Contains(member.Role) && !ManagerRoles.Contains(role))
                await EnsureAnotherBoardAdminAsync(boardId, userId, ct);
            log.Changed(boardId, BoardSubject.Member, member.User.DisplayName, BoardDetail.Role, member.Role.ToString(), role.ToString(), personId: userId);
            member.Role = role;
            await db.SaveChangesAsync(ct);
        }
        await tx.CommitAsync(ct);
        await events.AccessChangedAsync(userId, ct);
        await events.BoardChangedAsync(boardId, CancellationToken.None); // an admin with the Activity page open
        return await GetAsync(boardId, userId, ct);
    }

    /// <summary>
    /// Takes the user off the board and, in the same transaction, off this board's tickets as assignee
    /// (watches follow when watchers exist). Under the board lock, like assigning: an assign running at
    /// the same moment either commits first (and is removed here) or sees the user is gone.
    /// </summary>
    public async Task RemoveAsync(Guid boardId, Guid userId, CancellationToken ct)
    {
        await access.RequireAsync(Permission.BoardManageMembers, boardId, ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.LockBoardAsync(boardId, ct);
        var member = await db.BoardMembers.SingleOrDefaultAsync(m => m.BoardId == boardId && m.UserId == userId, ct)
                     ?? throw MemberNotFound();
        if (ManagerRoles.Contains(member.Role))
            await EnsureAnotherBoardAdminAsync(boardId, userId, ct);
        db.BoardMembers.Remove(member);
        // Not for roles that see every board (Workspace Admins): they still can, and stay assignable.
        var user = await db.Users.AsNoTracking().SingleAsync(u => u.Id == userId, ct);
        if (!RolePermissions.Grants(user.WorkspaceRole, null, Permission.BoardView))
            await BoardLeaver.UnassignAsync(db, [boardId], user, currentUser.UserId!.Value, time.GetUtcNow(), logged: true, ct);
        log.Add(boardId, BoardSubject.Member, userId == currentUser.UserId ? BoardAction.Left : BoardAction.Deleted, user.DisplayName, oldValue: member.Role.ToString(),
            personId: userId);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        await events.AccessChangedAsync(userId, ct); // off the board's live updates at once
        await events.BoardChangedAsync(boardId, ct); // their assignee spots are gone
    }

    /// <summary>
    /// Enabled users the caller may see (people who share a board with them; Workspace Admins see
    /// everyone) whose name or email contains <paramref name="query"/>. Never a full directory for
    /// Board Admins: someone outside their boards can only be added by exact email.
    /// </summary>
    public async Task<IReadOnlyList<UserLookupDto>> LookupAsync(string? query, CancellationToken ct)
    {
        var users = (await access.VisibleUsersAsync(ct)).AsNoTracking().Where(u => !u.IsDisabled);
        var q = query?.Trim();
        if (!string.IsNullOrEmpty(q))
        {
            var pattern = $"%{EscapeLike(q.ToLowerInvariant())}%";
            users = users.Where(u => EF.Functions.Like(u.DisplayName.ToLower(), pattern, "\\")
                                     || EF.Functions.Like(u.Email!.ToLower(), pattern, "\\"));
        }
        return await users.OrderBy(u => u.DisplayName).ThenBy(u => u.Email).Take(LookupLimit)
            .Select(u => new UserLookupDto(u.Id, u.DisplayName, u.Email!))
            .ToListAsync(ct);
    }

    /// <summary>
    /// The board roles that can manage members (today: Board Admin), read from RolePermissions. As a
    /// workspace Member, so a workspace role's own rights don't count.
    /// </summary>
    private static readonly BoardRole[] ManagerRoles = Enum.GetValues<BoardRole>()
        .Where(r => RolePermissions.Grants(WorkspaceRole.Member, r, Permission.BoardManageMembers)).ToArray();

    private static string EscapeLike(string s) =>
        s.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");

    /// <summary>
    /// Refuses to take away the board's last Board Admin, unless the caller manages every board
    /// through their workspace role. Locks the board's admin rows first, so two admins demoting each
    /// other at the same moment can't both pass the check.
    /// </summary>
    private async Task EnsureAnotherBoardAdminAsync(Guid boardId, Guid userId, CancellationToken ct)
    {
        if (await access.HasOnEveryBoardAsync(Permission.BoardManageMembers, ct))
            return;
        var admins = db.BoardMembers.Where(m => m.BoardId == boardId && ManagerRoles.Contains(m.Role));
        await admins.ExecuteUpdateAsync(s => s.SetProperty(m => m.Role, m => m.Role), ct);
        // A disabled admin can't sign in, so they don't keep the board manageable.
        if (!await admins.AnyAsync(m => m.UserId != userId && !m.User.IsDisabled, ct))
            throw new ConflictException("LAST_BOARD_ADMIN",
                "A board needs at least one Board Admin. Make someone else Board Admin first.");
    }

    private async Task<BoardMemberDto> GetAsync(Guid boardId, Guid userId, CancellationToken ct) =>
        await db.BoardMembers.AsNoTracking()
            .Where(m => m.BoardId == boardId && m.UserId == userId)
            .Select(m => new BoardMemberDto(m.UserId, m.User.DisplayName, m.User.Email!, m.Role, m.User.IsDisabled, m.AddedAt,
                User.AvatarUrlOf(m.UserId, m.User.HasAvatar, m.User.AvatarVersion)))
            .SingleAsync(ct);

    /// <summary>The JSON enum converter also accepts numbers, so {"role": 99} would bind.</summary>
    internal static void EnsureDefined(BoardRole role)
    {
        if (!Enum.IsDefined(role))
            throw new ValidationException("VALIDATION_FAILED", "Some fields are invalid.",
                new Dictionary<string, string[]> { ["role"] = ["Choose Admin or Member."] });
    }

    private static NotFoundException MemberNotFound() =>
        new("MEMBER_NOT_FOUND", "This person isn't on this board.");
}
