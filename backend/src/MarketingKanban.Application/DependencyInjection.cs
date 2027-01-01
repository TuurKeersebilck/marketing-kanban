using MarketingKanban.Application.Recurring;
using MarketingKanban.Application.Auth;
using MarketingKanban.Application.Boards;
using MarketingKanban.Application.Comments;
using MarketingKanban.Application.Attachments;
using MarketingKanban.Application.Labels;
using MarketingKanban.Application.Notifications;
using MarketingKanban.Application.Tickets;
using MarketingKanban.Application.Authorization;
using MarketingKanban.Application.Email;
using MarketingKanban.Application.Invites;
using MarketingKanban.Application.Users;
using MarketingKanban.Application.Workspaces;
using MarketingKanban.Domain.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace MarketingKanban.Application;

public static class DependencyInjection
{
    /// <summary>Registers application services. Each feature adds its services here.</summary>
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        // One instance per request behind both interfaces, so the audit sees the checks the services made.
        services.AddScoped<AccessService>();
        services.AddScoped<IAccessService>(sp => sp.GetRequiredService<AccessService>());
        services.AddScoped<IPermissionAudit>(sp => sp.GetRequiredService<AccessService>());

        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<LoginThrottle>();
        services.AddScoped<IPasswordHasher<User>, PasswordHasher<User>>();
        services.AddScoped<AuthService>();
        services.AddScoped<AccountService>();
        services.AddScoped<AdminBootstrapper>();
        services.AddScoped<EmailOutbox>();
        services.AddScoped<EmailOutboxProcessor>();
        services.AddScoped<TestEmailService>();
        services.AddScoped<InviteService>();
        services.AddScoped<PasswordResetService>();
        services.AddScoped<GoogleSignInService>();
        services.AddScoped<UserManagementService>();
        services.AddScoped<UserErasureService>();
        services.AddScoped<Branding>();
        services.AddScoped<WorkspaceService>();
        services.AddScoped<LegalTextService>();
        services.AddScoped<Activity.BoardLog>();
        services.AddScoped<BoardService>();
        services.AddScoped<BoardMemberService>();
        services.AddScoped<Imports.TrelloImportService>();
        services.AddScoped<ColumnService>();
        services.AddScoped<LabelService>();
        services.AddScoped<AttachmentService>();
        services.AddScoped<AttachmentSweeper>();
        services.AddScoped<TicketService>();
        services.AddScoped<CommentService>();
        services.AddScoped<NotificationPreferenceService>();
        services.AddScoped<TicketNotifier>();
        services.AddScoped<Realtime.InboxSignals>();
        services.AddScoped<Notifications.InboxService>();
        services.AddScoped<WorkspaceClock>();
        services.AddScoped<RecurringTaskService>();
        services.AddScoped<RecurringTicketGenerator>();
        services.AddScoped<ReminderProcessor>();
        services.AddScoped<AutoArchiveService>();
        services.AddScoped<BoardFieldService>();
        services.AddScoped<DescriptionTemplateService>();
        services.AddScoped<SavedFilterService>();
        services.AddScoped<Realtime.BoardViewCheck>();
        services.AddScoped<Search.SearchService>();
        services.AddScoped<Mcp.McpConnectionService>();
        services.AddScoped<Calendars.CalendarFeedService>();
        services.AddScoped<Feedback.FeedbackService>();
        services.AddScoped<NotificationDigestProcessor>();
        services.AddScoped<Deletions.DeletionService>();
        services.AddScoped<Activity.ActivityService>();
        return services;
    }
}
