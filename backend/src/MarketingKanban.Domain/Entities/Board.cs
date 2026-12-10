namespace MarketingKanban.Domain.Entities;

/// <summary>A kanban board. Only what the permission model needs; boards (#12) add the rest.</summary>
public class Board
{
    public Guid Id { get; set; }
    public string Name { get; set; } = "";

    /// <summary>Ticket key prefix, e.g. MKT. 2 to 6 uppercase letters, unique (validated in #12).</summary>
    public string Prefix { get; set; } = "";

    /// <summary>Archived boards are read-only: see RolePermissions.Grants.</summary>
    public bool IsArchived { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public ICollection<BoardMember> Members { get; } = new List<BoardMember>();
}
