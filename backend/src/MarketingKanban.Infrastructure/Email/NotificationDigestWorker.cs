using MarketingKanban.Application.Notifications;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace MarketingKanban.Infrastructure.Email;

/// <summary>Runs a notification digest pass every half minute. A failing pass is logged and the loop goes on.</summary>
public sealed class NotificationDigestWorker(IServiceScopeFactory scopes, ILogger<NotificationDigestWorker> logger) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(30);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval);
        do
        {
            try
            {
                using var scope = scopes.CreateScope();
                await scope.ServiceProvider.GetRequiredService<NotificationDigestProcessor>().ProcessDueAsync(stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(ex, "Notification digest pass failed");
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
