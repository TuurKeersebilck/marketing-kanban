using MarketingKanban.Application.Abstractions;
using MarketingKanban.Domain.Entities;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace MarketingKanban.Infrastructure.Persistence;

/// <summary>
/// Identity's user tables (no Identity roles: workspace and board roles are our own columns) plus
/// the domain. Exposed to Application as <see cref="IAppDbContext"/>. Also holds the Data
/// Protection keys that encrypt the auth cookie, so sign-ins survive restarts and redeploys.
/// </summary>
public class AppDbContext(DbContextOptions<AppDbContext> options)
    : IdentityUserContext<User, Guid>(options), IAppDbContext, IDataProtectionKeyContext
{
    public bool IsUniqueViolation(DbUpdateException exception) =>
        exception.InnerException is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation };

    public DbSet<Board> Boards => Set<Board>();
    public DbSet<BoardMember> BoardMembers => Set<BoardMember>();
    public DbSet<UserSession> UserSessions => Set<UserSession>();
    public DbSet<UserAvatar> UserAvatars => Set<UserAvatar>();
    public DbSet<EmailMessage> EmailMessages => Set<EmailMessage>();
    public DbSet<Invite> Invites => Set<Invite>();
    public DbSet<InviteBoard> InviteBoards => Set<InviteBoard>();
    public DbSet<PasswordResetToken> PasswordResetTokens => Set<PasswordResetToken>();
    public DbSet<Workspace> Workspaces => Set<Workspace>();
    public DbSet<LegalText> LegalTexts => Set<LegalText>();
    public DbSet<Column> Columns => Set<Column>();
    public DbSet<Ticket> Tickets => Set<Ticket>();
    public DbSet<TicketActivity> TicketActivity => Set<TicketActivity>();
    public DbSet<BoardActivity> BoardActivity => Set<BoardActivity>();
    public DbSet<TicketAssignee> TicketAssignees => Set<TicketAssignee>();
    public DbSet<Label> Labels => Set<Label>();
    public DbSet<TicketLabel> TicketLabels => Set<TicketLabel>();
    public DbSet<Attachment> Attachments => Set<Attachment>();
    public DbSet<Comment> Comments => Set<Comment>();
    public DbSet<TicketWatcher> TicketWatchers => Set<TicketWatcher>();
    public DbSet<CustomField> CustomFields => Set<CustomField>();
    public DbSet<TicketFieldValue> TicketFieldValues => Set<TicketFieldValue>();
    public DbSet<DescriptionTemplate> DescriptionTemplates => Set<DescriptionTemplate>();
    public DbSet<SavedFilter> SavedFilters => Set<SavedFilter>();
    public DbSet<NotificationDefault> NotificationDefaults => Set<NotificationDefault>();
    public DbSet<UserNotificationPreference> UserNotificationPreferences => Set<UserNotificationPreference>();
    public DbSet<PendingNotification> PendingNotifications => Set<PendingNotification>();
    public DbSet<InboxItem> InboxItems => Set<InboxItem>();
    public DbSet<RecurringTask> RecurringTasks => Set<RecurringTask>();
    public DbSet<RecurringTaskAssignee> RecurringTaskAssignees => Set<RecurringTaskAssignee>();
    public DbSet<RecurringTaskLabel> RecurringTaskLabels => Set<RecurringTaskLabel>();
    public DbSet<RecurringOccurrence> RecurringOccurrences => Set<RecurringOccurrence>();
    public DbSet<SentReminder> SentReminders => Set<SentReminder>();
    public DbSet<McpConnection> McpConnections => Set<McpConnection>();
    public DbSet<CalendarFeed> CalendarFeeds => Set<CalendarFeed>();
    public DbSet<McpCall> McpCalls => Set<McpCall>();
    public DbSet<FeedbackReport> FeedbackReports => Set<FeedbackReport>();
    public DbSet<Deletion> Deletions => Set<Deletion>();
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.HasPostgresExtension("pg_trgm"); // trigram indexes for search (#33); a trusted extension, no superuser needed

        // Plain table names instead of Identity's AspNet* defaults.
        modelBuilder.Entity<User>().ToTable("Users");
        modelBuilder.Entity<IdentityUserClaim<Guid>>().ToTable("UserClaims");
        modelBuilder.Entity<IdentityUserLogin<Guid>>().ToTable("UserLogins");
        modelBuilder.Entity<IdentityUserToken<Guid>>().ToTable("UserTokens");

        // Entity configuration lives in IEntityTypeConfiguration<T> classes in Configurations/.
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);
    }
}
