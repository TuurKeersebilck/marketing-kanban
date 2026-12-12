using MarketingKanban.Domain.Authorization;

namespace MarketingKanban.Domain.Entities;

/// <summary>
/// An invitation for an email address, optionally to one board with a role. At most one open
/// invite per (email, board): inviting again replaces the token (that is "resend"). Accepting any
/// open invite of an email creates the account and applies all of them.
/// </summary>
public class Invite
{
    public Guid Id { get; set; }
    public string Email { get; set; } = "";
    public string NormalizedEmail { get; set; } = "";
    public Guid? BoardId { get; set; }
    public BoardRole? BoardRole { get; set; }
    public Guid InvitedByUserId { get; set; }

    /// <summary>SHA-256 of the token, hex. The token itself only exists in the email.</summary>
    public string TokenHash { get; set; } = "";
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? AcceptedAt { get; set; }

    public Board? Board { get; set; }
}
