using MarketingKanban.Domain.Authorization;

namespace MarketingKanban.Tests.Authorization;

/// <summary>
/// Every role combination × every permission, against a table written out by hand from
/// business-rules#Users and roles (not derived from RolePermissions, so a wrong set there can't
/// also make the expectation wrong).
/// </summary>
public class RolePermissionsTests
{
    // Columns: WsAdmin | WsMember not on board | Board Member | Board Admin   (Y = granted)
    private const string Table = """
        WorkspaceManageUsers     Y - - -
        WorkspaceManageSettings  Y - - -
        BoardCreate              Y - - -
        BoardView                Y - Y Y
        BoardManage              Y - - Y
        BoardChangePrefix        Y - - -
        BoardManageMembers       Y - - Y
        BoardInvite              Y - - Y
        BoardArchive             Y - - -
        BoardDelete              - - - -
        TicketCreate             Y - Y Y
        TicketEdit               Y - Y Y
        TicketDelete             Y - Y Y
        TicketComment            Y - Y Y
        CommentDeleteAny         Y - - Y
        TicketWatch              Y - Y Y
        RecurringManage          Y - Y Y
        LabelCreate              Y - Y Y
        """;

    private static readonly (string Name, WorkspaceRole Workspace, BoardRole? Board)[] Callers =
    [
        ("Workspace Admin", WorkspaceRole.Admin, null),
        ("Workspace Member, not on the board", WorkspaceRole.Member, null),
        ("Board Member", WorkspaceRole.Member, BoardRole.Member),
        ("Board Admin", WorkspaceRole.Member, BoardRole.Admin),
    ];

    private static Dictionary<Permission, bool[]> Expected() =>
        Table.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(line => line.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .ToDictionary(cells => Enum.Parse<Permission>(cells[0]), cells => cells[1..].Select(c => c == "Y").ToArray());

    [Fact]
    public void The_table_covers_every_permission()
    {
        Assert.Equal(Enum.GetValues<Permission>().Order(), Expected().Keys.Order());
    }

    [Fact]
    public void Every_role_has_exactly_the_permissions_in_the_table()
    {
        var wrong = new List<string>();
        foreach (var (permission, row) in Expected())
        {
            for (var i = 0; i < Callers.Length; i++)
            {
                var (name, workspace, board) = Callers[i];
                var actual = RolePermissions.Grants(workspace, board, permission);
                if (actual != row[i])
                    wrong.Add($"{name} / {permission}: expected {row[i]}, got {actual}");
            }
        }

        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
    }

    [Fact]
    public void A_workspace_admin_who_is_also_a_board_member_keeps_every_permission()
    {
        // Deleting a board exists only once it is archived (#172), for anyone.
        Assert.All(Enum.GetValues<Permission>().Where(p => p != Permission.BoardDelete),
            p => Assert.True(RolePermissions.Grants(WorkspaceRole.Admin, BoardRole.Member, p)));
        Assert.True(RolePermissions.Grants(WorkspaceRole.Admin, BoardRole.Member, Permission.BoardDelete, boardArchived: true));
    }

    [Fact]
    public void An_archived_board_is_read_only_for_everyone_and_only_admins_can_restore_it()
    {
        var wrong = new List<string>();
        foreach (var permission in Enum.GetValues<Permission>().Where(p => p.Scope() == PermissionScope.Board))
        {
            foreach (var (name, workspace, board) in Callers)
            {
                var expected = permission switch
                {
                    Permission.BoardView => workspace == WorkspaceRole.Admin || board is not null,
                    Permission.BoardArchive or Permission.BoardDelete => workspace == WorkspaceRole.Admin,
                    _ => false,
                };
                var actual = RolePermissions.Grants(workspace, board, permission, boardArchived: true);
                if (actual != expected)
                    wrong.Add($"{name} / {permission} on an archived board: expected {expected}, got {actual}");
            }
        }

        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
    }

    [Fact]
    public void Archiving_doesnt_touch_workspace_permissions()
    {
        Assert.True(RolePermissions.Grants(WorkspaceRole.Admin, null, Permission.BoardCreate, boardArchived: true));
    }
}
