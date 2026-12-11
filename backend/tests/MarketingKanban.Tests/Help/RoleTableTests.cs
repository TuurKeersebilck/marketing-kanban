using System.Text.Json;
using MarketingKanban.Domain.Authorization;

namespace MarketingKanban.Tests.Help;

/// <summary>
/// The role table in the in-app help (#65, frontend/src/help/roles.json) says what RolePermissions grants:
/// a permission added, or a role given or denied one, fails here until the help says so too.
/// </summary>
public class RoleTableTests
{
    private sealed record Row(string Permission, string Label, bool WorkspaceAdmin, bool BoardAdmin, bool BoardMember, bool? ArchivedBoard);

    private static readonly Lazy<IReadOnlyList<Row>> Rows = new(() =>
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "frontend", "src", "help", "roles.json")))
            dir = dir.Parent;
        Assert.NotNull(dir); // the repository root, above the test's bin folder
        using var json = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir!.FullName, "frontend", "src", "help", "roles.json")));
        return json.RootElement.GetProperty("rows").Deserialize<List<Row>>(new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
    });

    [Fact]
    public void Every_permission_has_exactly_one_row_with_a_label()
    {
        Assert.Equal(Enum.GetNames<Permission>().Order(), Rows.Value.Select(r => r.Permission).Order());
        Assert.All(Rows.Value, r => Assert.False(string.IsNullOrWhiteSpace(r.Label)));
    }

    public static TheoryData<string> Permissions() => [.. Enum.GetNames<Permission>()];

    [Theory]
    [MemberData(nameof(Permissions))]
    public void The_row_matches_RolePermissions(string name)
    {
        var permission = Enum.Parse<Permission>(name);
        var row = Rows.Value.Single(r => r.Permission == name);

        Assert.Equal(RolePermissions.Grants(WorkspaceRole.Admin, null, permission), row.WorkspaceAdmin);
        Assert.Equal(RolePermissions.Grants(WorkspaceRole.Member, BoardRole.Admin, permission), row.BoardAdmin);
        Assert.Equal(RolePermissions.Grants(WorkspaceRole.Member, BoardRole.Member, permission), row.BoardMember);
        // A Workspace Member who isn't on the board has none of these: the help says so in words.
        Assert.False(RolePermissions.Grants(WorkspaceRole.Member, null, permission));
        if (permission.Scope() == PermissionScope.Workspace)
            Assert.Null(row.ArchivedBoard); // not about a board
        else // "still possible on an archived board", for whoever has it otherwise
            Assert.Equal(RolePermissions.Grants(WorkspaceRole.Admin, BoardRole.Admin, permission, boardArchived: true), row.ArchivedBoard);
    }
}
