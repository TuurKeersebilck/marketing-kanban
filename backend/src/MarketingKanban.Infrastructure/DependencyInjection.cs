using MarketingKanban.Application.Abstractions;
using MarketingKanban.Application.Email;
using MarketingKanban.Infrastructure.Email;
using MarketingKanban.Infrastructure.Persistence;
using MarketingKanban.Infrastructure.Storage;
using MarketingKanban.Infrastructure.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace MarketingKanban.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, string connectionString,
        IConfiguration configuration)
    {
        services.AddDbContext<AppDbContext>(options => options.UseNpgsql(connectionString)
            // Deleted tickets are filtered out (#231), so a query that goes from an assignee or activity row to its ticket leaves
            // out those of a deleted one. That is what we want; EF warns about it once per relation.
            .ConfigureWarnings(w => w.Ignore(CoreEventId.PossibleIncorrectRequiredNavigationWithQueryFilterInteractionWarning)));
        services.AddScoped<IAppDbContext>(sp => sp.GetRequiredService<AppDbContext>());

        // Keys that encrypt the auth cookie live in the database: a redeploy keeps everyone signed in.
        services.AddDataProtection()
            .SetApplicationName("MarketingKanban")
            .PersistKeysToDbContext<AppDbContext>();

        services.AddSingleton(SmtpOptions.FromConfiguration(configuration));
        services.AddSingleton<IEmailSender, SmtpEmailSender>();
        services.AddSingleton<IDescriptionSanitizer, DescriptionSanitizer>();
        services.AddSingleton<IMarkdownToHtml, MarkdownToHtml>();
        services.AddScoped<ITicketSearch, TicketSearch>();
        // /data/attachments (a named volume) in the container; next to the app when run locally.
        services.AddSingleton<IAttachmentStorage>(sp => new LocalAttachmentStorage(
            configuration["ATTACHMENTS_PATH"] is { Length: > 0 } path ? path : "data/attachments",
            sp.GetRequiredService<Microsoft.Extensions.Logging.ILogger<LocalAttachmentStorage>>()));
        // Off in tests (they run sweeps themselves).
        if (configuration.GetValue("ATTACHMENT_SWEEP_ENABLED", true))
            services.AddHostedService<AttachmentSweepWorker>();
        // Off in tests (they run passes themselves) and anywhere a second instance must not send.
        if (configuration.GetValue("EMAIL_WORKER_ENABLED", true))
            services.AddHostedService<EmailOutboxWorker>();
        // Off in tests (they run passes themselves); one instance only, like the outbox.
        if (configuration.GetValue("NOTIFICATION_WORKER_ENABLED", true))
            services.AddHostedService<NotificationDigestWorker>();
        // Off in tests (they run passes themselves). Safe with more instances: the occurrence key stops duplicates.
        if (configuration.GetValue("RECURRING_WORKER_ENABLED", true))
            services.AddHostedService<Recurring.RecurringTicketWorker>();
        // Off in tests (they run passes themselves). Safe with more instances: SentReminders' key stops doubles.
        if (configuration.GetValue("REMINDER_WORKER_ENABLED", true))
            services.AddHostedService<ReminderWorker>();
        // Off in tests (they run passes themselves). Safe with more instances: each archive re-checks in its UPDATE.
        if (configuration.GetValue("AUTO_ARCHIVE_WORKER_ENABLED", true))
            services.AddHostedService<Recurring.AutoArchiveWorker>();
        // Off in tests (they run passes themselves). Safe with more instances: a delete by age.
        if (configuration.GetValue("INBOX_CLEANUP_WORKER_ENABLED", true))
            services.AddHostedService<Notifications.InboxCleanupWorker>();
        // Off in tests too. Safe with more instances: each removal takes the board lock and looks again.
        if (configuration.GetValue("DELETED_CLEANUP_WORKER_ENABLED", true))
            services.AddHostedService<Deletions.DeletedCleanupWorker>();

        services.AddHealthChecks()
            .AddDbContextCheck<AppDbContext>("database");

        return services;
    }
}
