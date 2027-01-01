using MarketingKanban.Domain.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace MarketingKanban.Application.Abstractions;

/// <summary>
/// The database as Application services see it: query the sets with EF LINQ, then SaveChangesAsync.
/// Implemented by AppDbContext in Infrastructure; Application never references Npgsql.
/// Each feature adds its DbSets here.
/// </summary>
public interface IAppDbContext
{
    DbSet<User> Users { get; }
    DbSet<Board> Boards { get; }
    DbSet<BoardMember> BoardMembers { get; }
    /// <summary>Connected Google accounts (#200): provider and Google's subject are the key, so one account belongs to one user.</summary>
    DbSet<IdentityUserLogin<Guid>> UserLogins { get; }
    DbSet<UserSession> UserSessions { get; }
    DbSet<UserAvatar> UserAvatars { get; }
    DbSet<EmailMessage> EmailMessages { get; }
    DbSet<Invite> Invites { get; }
    DbSet<InviteBoard> InviteBoards { get; }
    DbSet<PasswordResetToken> PasswordResetTokens { get; }
    DbSet<Workspace> Workspaces { get; }
    DbSet<LegalText> LegalTexts { get; }
    DbSet<Column> Columns { get; }
    DbSet<Ticket> Tickets { get; }
    DbSet<TicketActivity> TicketActivity { get; }
    DbSet<BoardActivity> BoardActivity { get; }
    DbSet<TicketAssignee> TicketAssignees { get; }
    DbSet<Label> Labels { get; }
    DbSet<TicketLabel> TicketLabels { get; }
    DbSet<Attachment> Attachments { get; }
    DbSet<Comment> Comments { get; }
    DbSet<TicketWatcher> TicketWatchers { get; }
    DbSet<CustomField> CustomFields { get; }
    DbSet<TicketFieldValue> TicketFieldValues { get; }
    DbSet<DescriptionTemplate> DescriptionTemplates { get; }
    DbSet<SavedFilter> SavedFilters { get; }
    DbSet<NotificationDefault> NotificationDefaults { get; }
    DbSet<UserNotificationPreference> UserNotificationPreferences { get; }
    DbSet<PendingNotification> PendingNotifications { get; }
    DbSet<InboxItem> InboxItems { get; }
    DbSet<RecurringTask> RecurringTasks { get; }
    DbSet<RecurringTaskAssignee> RecurringTaskAssignees { get; }
    DbSet<RecurringTaskLabel> RecurringTaskLabels { get; }
    DbSet<RecurringOccurrence> RecurringOccurrences { get; }
    DbSet<SentReminder> SentReminders { get; }
    DbSet<McpConnection> McpConnections { get; }
    DbSet<McpCall> McpCalls { get; }
    DbSet<CalendarFeed> CalendarFeeds { get; }
    DbSet<FeedbackReport> FeedbackReports { get; }
    DbSet<Deletion> Deletions { get; }

    /// <summary>Change tracking state of a loaded entity (e.g. "did this edit change anything").</summary>
    EntityEntry<TEntity> Entry<TEntity>(TEntity entity) where TEntity : class;

    /// <summary>A unique index or primary key refused the save (as opposed to a foreign key, a deadlock or a lost connection).</summary>
    bool IsUniqueViolation(DbUpdateException exception);

    /// <summary>For batch workers: forget what a failed step left tracked, so the next step's save doesn't carry it.</summary>
    ChangeTracker ChangeTracker { get; }

    /// <summary>For explicit transactions, when an atomic claim (ExecuteUpdate) and tracked changes must commit together.</summary>
    DatabaseFacade Database { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}
