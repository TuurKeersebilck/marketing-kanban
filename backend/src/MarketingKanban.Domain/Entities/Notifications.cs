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

/// <summary>
/// One change waiting to be emailed to one watcher (business-rules#Notifications), written in the same
/// transaction as the change. The digest sends a recipient's rows for a ticket together, five minutes after
/// the first of them, and deletes them. Removed with the ticket.
/// </summary>
public class PendingNotification
{
    public const int MaxTextLength = 500;

    public Guid Id { get; set; }
    public Guid TicketId { get; set; }
    public Guid RecipientId { get; set; }
    public Guid ActorId { get; set; }
    public NotificationEvent Event { get; set; }

    /// <summary>What happened, after the actor's name: "moved it from To Do to In Progress". Plain text.</summary>
    public string Text { get; set; } = "";

    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>Digest passes that failed on this row's group; the group is dropped at NotificationDigestProcessor.MaxAttempts.</summary>
    public int Attempts { get; set; }

    public Ticket Ticket { get; set; } = null!;
    public User Recipient { get; set; } = null!;
    public User Actor { get; set; } = null!;
}
