namespace MarketingKanban.Domain.Entities;

/// <summary>
/// One signed-in browser. The auth cookie carries this id; every request checks the row still
/// exists, so logout (delete the row) and disabling a user (delete all rows) end sessions at once.
/// </summary>
public class UserSession
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>Refreshed at most hourly; sessions unused for longer than the cookie lifetime are pruned.</summary>
    public DateTimeOffset LastSeenAt { get; set; }

    public User User { get; set; } = null!;
}
