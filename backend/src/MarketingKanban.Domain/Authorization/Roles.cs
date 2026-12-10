namespace MarketingKanban.Domain.Authorization;

/// <summary>A user's role in the workspace (the whole instance).</summary>
public enum WorkspaceRole
{
    /// <summary>Sees only the boards they are a member of. External partners are Members too.</summary>
    Member,
    /// <summary>Everything, including every board without being a member of it.</summary>
    Admin,
}

/// <summary>A user's role on one board.</summary>
public enum BoardRole
{
    Member,
    Admin,
}
