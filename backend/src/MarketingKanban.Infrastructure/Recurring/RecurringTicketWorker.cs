using MarketingKanban.Application.Recurring;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace MarketingKanban.Infrastructure.Recurring;

/// <summary>
/// Looks for due recurring occurrences every minute, so tickets appear just after 06:00 workspace time.
/// The query is cheap (an index on the next run date). A failing pass is logged and the loop goes on.
/// </summary>
public sealed class RecurringTicketWorker(IServiceScopeFactory scopes, ILogger<RecurringTicketWorker> logger) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval);
        do
        {
            try
            {
                using var scope = scopes.CreateScope();
                var created = await scope.ServiceProvider.GetRequiredService<RecurringTicketGenerator>().ProcessDueAsync(stoppingToken);
                if (created > 0)
                    logger.LogInformation("Created {Count} recurring tickets", created);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(ex, "Recurring ticket pass failed");
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
