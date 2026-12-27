namespace MarketingKanban.Domain.Entities;

/// <summary>A one-hour, single-use password reset. Only the SHA-256 of the token is stored.</summary>
public class PasswordResetToken
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public string TokenHash { get; set; } = "";
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    /// <summary>When it stopped working before its time: used, replaced by a newer one, or ended by a password change.</summary>
    public DateTimeOffset? UsedAt { get; set; }
}
