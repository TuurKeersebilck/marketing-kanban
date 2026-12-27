using MarketingKanban.Application.Deletions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace MarketingKanban.Infrastructure.Deletions;

/// <summary>Deletes for good, every hour, what was deleted on a board more than 30 days ago (#231). A failing pass is logged and the loop goes on.</summary>
public sealed class DeletedCleanupWorker(IServiceScopeFactory scopes, ILogger<DeletedCleanupWorker> logger) : BackgroundService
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
                var removed = await scope.ServiceProvider.GetRequiredService<DeletionService>().CleanupAsync(stoppingToken);
                if (removed > 0)
                    logger.LogInformation("Deleted {Count} things for good that were deleted 30 days ago", removed);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(ex, "Cleanup of deleted things failed");
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
