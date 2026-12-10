using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;

namespace MarketingKanban.Application.Authorization;

/// <summary>
/// The one place that decides whether the current user may do something. Services call this, never
/// compare role names. Outcomes, in this order:
/// <list type="bullet">
/// <item>No signed-in, enabled user: 401 <c>UNAUTHORIZED</c> (same code as the pipeline's bodiless 401).</item>
/// <item>Board scope, and the board doesn't exist or the caller can't see it: 404 <c>BOARD_NOT_FOUND</c>,
/// so ids of other boards reveal nothing.</item>
/// <item>The caller can see the board (or it is a workspace permission) but lacks the permission: 403 <c>FORBIDDEN</c>.</item>
/// </list>
/// The caller and each board are cached for the request: check before changing roles, memberships,
/// archive state or the user's status, not after.
/// </summary>
public interface IAccessService
{
    /// <summary>Requires a workspace-scope permission (e.g. BoardCreate).</summary>
    Task RequireAsync(Permission permission, CancellationToken cancellationToken = default);

    /// <summary>Requires a board-scope permission on <paramref name="boardId"/>.</summary>
    Task RequireAsync(Permission permission, Guid boardId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Whether the caller has the permission, for showing or hiding actions. Never throws for a
    /// missing permission or board. Doesn't count as a check for [RequiresPermission].
    /// </summary>
    Task<bool> HasAsync(Permission permission, Guid? boardId = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// Every board permission the caller has on this board, read fresh (not from the request cache),
    /// so it is right after an archive or restore in the same request. For showing actions only.
    /// </summary>
    Task<IReadOnlyList<Permission>> BoardPermissionsAsync(Guid boardId, CancellationToken cancellationToken = default);

    /// <summary>
    /// The boards the caller can see (BoardView), archived ones included, as a query to compose
    /// further. Every board list starts here.
    /// </summary>
    Task<IQueryable<Board>> VisibleBoardsAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// The users the caller may see in lookups: everyone who shares a board with them (themselves
    /// included), or every user for callers who see every board. Archived boards count: their
    /// members can still open them and list who is on them. Disabled users included; filter
    /// them where they mustn't be offered. Every user lookup starts here.
    /// </summary>
    Task<IQueryable<User>> VisibleUsersAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Whether the caller has this board permission on every board through their workspace role
    /// alone, without a board membership (today: Workspace Admins).
    /// </summary>
    Task<bool> HasOnEveryBoardAsync(Permission permission, CancellationToken cancellationToken = default);
}

/// <summary>The permissions RequireAsync granted during this request; read by the API's drift check.</summary>
public interface IPermissionAudit
{
    IReadOnlyCollection<Permission> Granted { get; }
}
