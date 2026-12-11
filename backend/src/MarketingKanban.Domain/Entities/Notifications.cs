namespace MarketingKanban.Domain.Entities;

/// <summary>
/// What a watcher can be emailed about (business-rules#Notifications). Reminder types join in Phase 3.
/// Stored by name: never renumber, only add.
/// </summary>
public enum NotificationEvent
{
    /// <summary>Someone assigned you to a ticket.</summary>
    Assigned,
    /// <summary>A ticket you watch moved to another column.</summary>
    StatusChanged,
    /// <summary>A ticket you watch got a new, changed or removed due date.</summary>
    DueDateChanged,
    /// <summary>Someone commented on a ticket you watch.</summary>
    Commented,
}

/// <summary>
/// The Workspace Admin's default for one event: on or off for everyone who hasn't chosen. No row means
/// the built-in default, <see cref="BuiltIn"/>.
/// </summary>
public class NotificationDefault
{
    /// <summary>Every event is on until an admin turns it off.</summary>
    public const bool BuiltIn = true;

    public NotificationEvent Event { get; set; }
    public bool Enabled { get; set; }
}

/// <summary>
/// A user's own choice for one event, over the workspace default. No row is "use the default" (null in the API).
/// </summary>
public class UserNotificationPreference
{
    public Guid UserId { get; set; }
    public NotificationEvent Event { get; set; }
    public bool Enabled { get; set; }

    public User User { get; set; } = null!;
}
