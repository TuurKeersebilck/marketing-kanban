using MarketingKanban.Application.Email;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace MarketingKanban.Infrastructure.Email;

/// <summary>Runs an outbox pass every few seconds. A failing pass is logged and the loop goes on.</summary>
public sealed class EmailOutboxWorker(IServiceScopeFactory scopes, IEmailSender sender, ILogger<EmailOutboxWorker> logger)
    : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(10);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!sender.IsConfigured)
            logger.LogWarning("SMTP is not configured (SMTP_HOST, SMTP_FROM): email stays queued until it is");

        using var timer = new PeriodicTimer(Interval);
        do
        {
            try
            {
                using var scope = scopes.CreateScope();
                await scope.ServiceProvider.GetRequiredService<EmailOutboxProcessor>().ProcessDueAsync(stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(ex, "Email outbox pass failed");
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
