using MarketingKanban.Application.Mcp;
using MarketingKanban.Application.Notifications;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace MarketingKanban.Infrastructure.Notifications;

/// <summary>Removes old notifications under the bell (#95) and of AI assistants (#156) every hour. A failing pass is logged and the loop goes on.</summary>
public sealed class InboxCleanupWorker(IServiceScopeFactory scopes, ILogger<InboxCleanupWorker> logger) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromHours(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval);
        do
        {
            try
            {
                using var scope = scopes.CreateScope();
                var removed = await scope.ServiceProvider.GetRequiredService<InboxService>().CleanupAsync(stoppingToken);
                if (removed > 0)
                    logger.LogInformation("Removed {Count} old notifications", removed);
                removed = await scope.ServiceProvider.GetRequiredService<McpConnectionService>().CleanupAsync(stoppingToken);
                if (removed > 0)
                    logger.LogInformation("MCP: removed {Count} old call records and ended connections", removed);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(ex, "Cleanup of notifications and AI assistant records failed");
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
