using MarketingKanban.Application.Abstractions;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;

namespace MarketingKanban.Application.Authorization;

/// <summary>Who can be assigned on a board: enabled, and able to see it (a member, or a role that sees every board).</summary>
public static class Assignees
{
    /// <summary>Workspace roles that see every board (Workspace Admin), from RolePermissions, not by name.</summary>
    private static readonly WorkspaceRole[] SeeEveryBoard = Enum.GetValues<WorkspaceRole>()
        .Where(r => RolePermissions.Grants(r, null, Permission.BoardView)).ToArray();

    public static IQueryable<User> Assignable(IAppDbContext db, Guid boardId) =>
        db.Users.Where(u => !u.IsDisabled
                            && (SeeEveryBoard.Contains(u.WorkspaceRole)
                                || db.BoardMembers.Any(m => m.BoardId == boardId && m.UserId == u.Id)));

    /// <summary>Who can be assigned on at least one of these boards; nobody when there are none.</summary>
    public static IQueryable<User> AssignableOnAny(IAppDbContext db, IQueryable<Board> boards) =>
        db.Users.Where(u => !u.IsDisabled
                            && ((SeeEveryBoard.Contains(u.WorkspaceRole) && boards.Any())
                                || db.BoardMembers.Any(m => m.UserId == u.Id && boards.Any(b => b.Id == m.BoardId))));
}
