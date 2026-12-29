namespace MarketingKanban.Domain.Entities;

/// <summary>
/// What someone can be emailed about (business-rules#Notifications and #Reminders).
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
    /// <summary>Reminder (#32): a ticket you're assigned to is due tomorrow.</summary>
    DueTomorrow,
    /// <summary>Reminder: a ticket you're assigned to is due today.</summary>
    DueToday,
    /// <summary>Reminder, once: a ticket you're assigned to is past its due date.</summary>
    Overdue,
    /// <summary>Not an email of its own: the three reminders also for tickets you only watch. Off unless chosen.</summary>
    RemindersForWatched,
    /// <summary>Someone mentioned you in a comment (#94). Needs no watching.</summary>
    Mentioned,
}

/// <summary>A reminder that went out (#32): once per ticket, person, kind and due date. A new due date is a new key.</summary>
public class SentReminder
{
    public Guid TicketId { get; set; }
    public Guid UserId { get; set; }

    /// <summary>DueTomorrow, DueToday or Overdue.</summary>
    public NotificationEvent Kind { get; set; }

    public DateOnly DueDate { get; set; }
    public DateTimeOffset SentAt { get; set; }
}

/// <summary>
/// The Workspace Admin's default for one event: on or off for everyone who hasn't chosen. No row means
/// the built-in default, <see cref="BuiltIn"/>.
/// </summary>
public class NotificationDefault
{
    /// <summary>Every event is on until an admin turns it off, except reminders for watched tickets (opt in).</summary>
    public static bool BuiltIn(NotificationEvent notificationEvent) => notificationEvent != NotificationEvent.RemindersForWatched;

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
/// transaction as the change. The digest sends a recipient's rows together, five minutes after the first of them
/// (a ticket with a mention apart, #262), and deletes them. Removed with the ticket.
/// </summary>
public class PendingNotification
{
    public const int MaxTextLength = 500;

    public Guid Id { get; set; }
    public Guid TicketId { get; set; }
    public Guid RecipientId { get; set; }
    public Guid ActorId { get; set; }
    public NotificationEvent Event { get; set; }

    /// <summary>The comment it is about ("commented", "mentioned you"): deleted with it, so its text isn't sent anymore (#216).</summary>
    public Guid? CommentId { get; set; }

    /// <summary>What happened, after the actor's name: "moved it from To Do to In Progress". Plain text.</summary>
    public string Text { get; set; } = "";

    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>Digest passes that failed on the email this row was in; dropped at NotificationDigestProcessor.MaxAttempts.</summary>
    public int Attempts { get; set; }

    public Ticket Ticket { get; set; } = null!;
    public User Recipient { get; set; } = null!;
    public User Actor { get; set; } = null!;
}

/// <summary>
/// One notification under the bell (#95): every ticket update and reminder for its recipient, whatever their
/// email choices, at once rather than after the digest's five minutes. Kept <see cref="RetentionDays"/> days,
/// removed with the ticket.
/// </summary>
public class InboxItem
{
    public const int RetentionDays = 30;

    public Guid Id { get; set; }
    public Guid RecipientId { get; set; }
    public Guid TicketId { get; set; }

    /// <summary>Who did it; null for reminders.</summary>
    public Guid? ActorId { get; set; }

    public NotificationEvent Event { get; set; }

    /// <summary>The comment it is about: deleted with it. Null for anything else, and for items from before #216.</summary>
    public Guid? CommentId { get; set; }

    /// <summary>After the actor's name ("commented: …"), or on its own for a reminder ("Due today"). Plain text.</summary>
    public string Text { get; set; } = "";

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? ReadAt { get; set; }

    public Ticket Ticket { get; set; } = null!;
    public User Recipient { get; set; } = null!;
    public User? Actor { get; set; }
}
