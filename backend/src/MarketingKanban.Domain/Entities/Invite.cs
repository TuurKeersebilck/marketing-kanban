using MarketingKanban.Domain.Authorization;

namespace MarketingKanban.Domain.Entities;

/// <summary>
/// An invitation for an email address: the workspace role and boards the account gets when it is accepted (#190).
/// At most one open invite per email. Every new mail replaces the token, so only the newest link works.
/// </summary>
public class Invite
{
    public Guid Id { get; set; }
    public string Email { get; set; } = "";
    public string NormalizedEmail { get; set; } = "";
    public WorkspaceRole WorkspaceRole { get; set; } = WorkspaceRole.Member;

    /// <summary>
    /// Made in Settings → Users, so it stands without boards. One made from a board is only about boards.
    /// </summary>
    public bool ByWorkspaceAdmin { get; set; }

    /// <summary>Who sent the newest mail.</summary>
    public Guid InvitedByUserId { get; set; }

    /// <summary>SHA-256 of the token, hex. The token itself only exists in the email.</summary>
    public string TokenHash { get; set; } = "";
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? AcceptedAt { get; set; }

    public List<InviteBoard> Boards { get; set; } = [];
}

/// <summary>A board an invite gives access to, and the role on it.</summary>
public class InviteBoard
{
    public Guid InviteId { get; set; }
    public Guid BoardId { get; set; }
    public BoardRole Role { get; set; }

    public Board Board { get; set; } = null!;
}
