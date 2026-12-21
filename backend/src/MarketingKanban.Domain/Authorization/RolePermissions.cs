namespace MarketingKanban.Domain.Authorization;

/// <summary>
/// The single role → permission table. Pure and static: no database, no configuration (yet).
/// </summary>
public static class RolePermissions
{
    private static readonly IReadOnlySet<Permission> BoardMember = new HashSet<Permission>
    {
        Permission.BoardView,
        Permission.TicketCreate,
        Permission.TicketEdit,
        Permission.TicketDelete,
        Permission.TicketComment,
        Permission.TicketWatch,
        Permission.RecurringManage,
        Permission.LabelCreate,
    };

    private static readonly IReadOnlySet<Permission> BoardAdmin = new HashSet<Permission>(BoardMember)
    {
        Permission.BoardManage,
        Permission.BoardManageMembers,
        Permission.BoardInvite,
        Permission.CommentDeleteAny,
    };

    /// <summary>Workspace Members get no workspace-scope permissions by default (not even BoardCreate).</summary>
    private static readonly IReadOnlySet<Permission> WorkspaceMember = new HashSet<Permission>();

    /// <summary>What can still happen on an archived board: it is read-only until restored.</summary>
    private static readonly IReadOnlySet<Permission> AllowedOnArchivedBoard = new HashSet<Permission>
    {
        Permission.BoardView,
        Permission.BoardArchive,
        Permission.BoardDelete,
    };

    /// <summary>
    /// Whether a user with these roles has the permission. AccessService.VisibleBoardsAsync repeats the
    /// BoardView rule as a query (admins: all boards, others: boards they are on); change both together.
    /// AccessServiceTests.Visible_boards_agree_with_BoardView_for_every_caller fails if they drift. <paramref name="boardRole"/> is the user's
    /// role on the board being accessed, or null when they aren't a member (or for workspace scope).
    /// A Workspace Admin has every permission on every board, member or not. On an archived board
    /// only viewing, restoring and deleting remain; deleting exists only there.
    /// </summary>
    public static bool Grants(WorkspaceRole workspaceRole, BoardRole? boardRole, Permission permission,
        bool boardArchived = false)
    {
        if (boardArchived && permission.Scope() == PermissionScope.Board && !AllowedOnArchivedBoard.Contains(permission))
            return false;
        if (permission == Permission.BoardDelete && !boardArchived)
            return false;

        if (workspaceRole == WorkspaceRole.Admin)
            return true;

        return permission.Scope() switch
        {
            PermissionScope.Workspace => WorkspaceMember.Contains(permission),
            _ => boardRole switch
            {
                BoardRole.Admin => BoardAdmin.Contains(permission),
                BoardRole.Member => BoardMember.Contains(permission),
                _ => false,
            },
        };
    }
}
