namespace MarketingKanban.Domain.Entities;

/// <summary>
/// Someone's calendar feed (#260): one address at most, that their own calendar reads without signing in. No row: switched
/// off. The secret in the address is only stored as a hash, so it can be shown once. Deleting the row ends it at once.
/// </summary>
public class CalendarFeed
{
    public Guid UserId { get; set; }
    public string TokenHash { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }

    public User User { get; set; } = null!;
}
