using MarketingKanban.Application.Abstractions;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;
using MarketingKanban.Domain.Exceptions;
using Microsoft.EntityFrameworkCore;

namespace MarketingKanban.Application.Authorization;

/// <summary>Scoped per request: the user and each board are loaded once and then cached.</summary>
public sealed class AccessService(IAppDbContext db, ICurrentUser currentUser) : IAccessService, IPermissionAudit
{
    private sealed record Caller(Guid Id, WorkspaceRole Role);
    private sealed record BoardAccess(bool Archived, BoardRole? Role);

    private Caller? _caller;
    private readonly Dictionary<Guid, BoardAccess?> _boards = [];
    private readonly HashSet<Permission> _granted = [];

    public IReadOnlyCollection<Permission> Granted => _granted;

    public async Task RequireAsync(Permission permission, CancellationToken cancellationToken = default)
    {
        EnsureScope(permission, PermissionScope.Workspace);
        var caller = await RequireCallerAsync(cancellationToken);

        if (!RolePermissions.Grants(caller.Role, null, permission))
            throw Forbidden();

        _granted.Add(permission);
    }

    public async Task RequireAsync(Permission permission, Guid boardId, CancellationToken cancellationToken = default)
    {
        EnsureScope(permission, PermissionScope.Board);
        var caller = await RequireCallerAsync(cancellationToken);
        var board = await LoadBoardAsync(caller, boardId, cancellationToken);

        if (board is null || !RolePermissions.Grants(caller.Role, board.Role, Permission.BoardView, board.Archived))
            throw new NotFoundException("BOARD_NOT_FOUND", "Board not found.");

        if (!RolePermissions.Grants(caller.Role, board.Role, permission, board.Archived))
            throw Forbidden();

        _granted.Add(permission);
    }

    public async Task<bool> HasAsync(Permission permission, Guid? boardId = null, CancellationToken cancellationToken = default)
    {
        EnsureScope(permission, boardId is null ? PermissionScope.Workspace : PermissionScope.Board);
        var caller = await LoadCallerAsync(cancellationToken);
        if (caller is null)
            return false;

        if (boardId is null)
            return RolePermissions.Grants(caller.Role, null, permission);

        var board = await LoadBoardAsync(caller, boardId.Value, cancellationToken);
        return board is not null && RolePermissions.Grants(caller.Role, board.Role, permission, board.Archived);
    }

    public async Task<IReadOnlyList<Permission>> BoardPermissionsAsync(Guid boardId, CancellationToken cancellationToken = default)
    {
        var caller = await LoadCallerAsync(cancellationToken);
        if (caller is null)
            return [];
        _boards.Remove(boardId);
        var board = await LoadBoardAsync(caller, boardId, cancellationToken);
        if (board is null)
            return [];
        return Enum.GetValues<Permission>()
            .Where(p => p.Scope() == PermissionScope.Board && RolePermissions.Grants(caller.Role, board.Role, p, board.Archived))
            .ToList();
    }

    public async Task<IQueryable<Board>> VisibleBoardsAsync(CancellationToken cancellationToken = default)
    {
        var caller = await RequireCallerAsync(cancellationToken);

        // Must agree with RolePermissions.Grants(.., BoardView): admins see every board, everyone
        // else the boards they are a member of (any board role grants BoardView).
        return caller.Role == WorkspaceRole.Admin
            ? db.Boards
            : db.Boards.Where(b => b.Members.Any(m => m.UserId == caller.Id));
    }

    public async Task<IQueryable<User>> VisibleUsersAsync(CancellationToken cancellationToken = default)
    {
        var caller = await RequireCallerAsync(cancellationToken);
        if (RolePermissions.Grants(caller.Role, null, Permission.BoardView))
            return db.Users;
        var myBoards = db.BoardMembers.Where(m => m.UserId == caller.Id).Select(m => m.BoardId);
        return db.Users.Where(u => u.Id == caller.Id || db.BoardMembers.Any(m => m.UserId == u.Id && myBoards.Contains(m.BoardId)));
    }

    public async Task<bool> HasOnEveryBoardAsync(Permission permission, CancellationToken cancellationToken = default)
    {
        EnsureScope(permission, PermissionScope.Board);
        var caller = await LoadCallerAsync(cancellationToken);
        return caller is not null && RolePermissions.Grants(caller.Role, null, permission);
    }

    private async Task<Caller> RequireCallerAsync(CancellationToken cancellationToken) =>
        await LoadCallerAsync(cancellationToken)
        ?? throw new UnauthorizedException("UNAUTHORIZED", "You need to sign in.");

    /// <summary>Null when nobody is signed in, or the account no longer exists or is disabled.</summary>
    private async Task<Caller?> LoadCallerAsync(CancellationToken cancellationToken)
    {
        if (_caller is not null)
            return _caller;
        if (currentUser.UserId is not { } id)
            return null;

        var user = await db.Users.AsNoTracking()
            .Where(u => u.Id == id && !u.IsDisabled)
            .Select(u => new { u.WorkspaceRole })
            .SingleOrDefaultAsync(cancellationToken);

        return _caller = user is null ? null : new Caller(id, user.WorkspaceRole);
    }

    /// <summary>Null when the board doesn't exist.</summary>
    private async Task<BoardAccess?> LoadBoardAsync(Caller caller, Guid boardId, CancellationToken cancellationToken)
    {
        if (_boards.TryGetValue(boardId, out var cached))
            return cached;

        var board = await db.Boards.AsNoTracking()
            .Where(b => b.Id == boardId)
            .Select(b => new BoardAccess(
                b.IsArchived,
                b.Members.Where(m => m.UserId == caller.Id).Select(m => (BoardRole?)m.Role).FirstOrDefault()))
            .SingleOrDefaultAsync(cancellationToken);

        return _boards[boardId] = board;
    }

    private static void EnsureScope(Permission permission, PermissionScope expected)
    {
        if (permission.Scope() != expected)
            throw new ArgumentException(
                $"{permission} is a {permission.Scope()} permission; call the overload for that scope.", nameof(permission));
    }

    private static ForbiddenException Forbidden() =>
        new("FORBIDDEN", "You don't have permission to do this.");
}
