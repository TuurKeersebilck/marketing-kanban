namespace MarketingKanban.Domain.Authorization;

/// <summary>
/// What a user may do. Endpoints and services check permissions, never role names, so roles can
/// later become configurable (or a read-only role can be added) by changing only
/// <see cref="RolePermissions"/>. See vault MarketingKanban/business-rules#Users and roles.
/// </summary>
public enum Permission
{
    // Workspace scope: checked without a board.
    WorkspaceManageUsers,
    WorkspaceManageSettings,
    BoardCreate,

    // Board scope: checked against one board.
    BoardView,
    /// <summary>Board settings: name, columns, labels (creating one alone is LabelCreate).</summary>
    BoardManage,
    /// <summary>
    /// Change a board's prefix (on top of BoardManage). No board role has it: Workspace Admins only, so a
    /// Board Admin can't probe which prefixes boards they can't see use (vault security.md).
    /// </summary>
    BoardChangePrefix,
    /// <summary>Change and remove board members, and add existing users.</summary>
    BoardManageMembers,
    /// <summary>Invite people by email to this board.</summary>
    BoardInvite,
    /// <summary>Archive and restore a board. No board role has it: Workspace Admins only.</summary>
    BoardArchive,
    /// <summary>
    /// Delete a board for good, with everything on it (#172). Only on an archived board, so archiving stays the
    /// reversible first step; no board role has it: Workspace Admins only.
    /// </summary>
    BoardDelete,
    TicketCreate,
    /// <summary>Edit, move, assign, label and archive tickets.</summary>
    TicketEdit,
    TicketDelete,
    /// <summary>Write comments, and edit and delete your own.</summary>
    TicketComment,
    /// <summary>Delete anyone's comment (on top of TicketComment).</summary>
    CommentDeleteAny,
    /// <summary>Add and remove a ticket's watchers, yourself included.</summary>
    TicketWatch,
    /// <summary>Create, edit, pause and delete a board's recurring ticket templates.</summary>
    RecurringManage,
    /// <summary>
    /// Create a label on the board, typed into the ticket's label picker (#92). Renaming, recolouring
    /// and deleting labels stay BoardManage.
    /// </summary>
    LabelCreate,
}

public enum PermissionScope
{
    Workspace,
    Board,
}

public static class PermissionExtensions
{
    public static PermissionScope Scope(this Permission permission) => permission switch
    {
        Permission.WorkspaceManageUsers or Permission.WorkspaceManageSettings or Permission.BoardCreate
            => PermissionScope.Workspace,
        _ => PermissionScope.Board,
    };
}
