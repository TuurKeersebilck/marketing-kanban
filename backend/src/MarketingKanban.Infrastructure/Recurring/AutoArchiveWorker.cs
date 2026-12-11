using MarketingKanban.Application.Boards;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace MarketingKanban.Infrastructure.Recurring;

/// <summary>
/// Archives Done tickets past their board's auto-archive days, hourly: the rule is by calendar day, so a ticket
/// goes within the hour after its day comes. A failing pass is logged and the loop goes on.
/// </summary>
public sealed class AutoArchiveWorker(IServiceScopeFactory scopes, ILogger<AutoArchiveWorker> logger) : BackgroundService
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
                var archived = await scope.ServiceProvider.GetRequiredService<AutoArchiveService>().RunAsync(stoppingToken);
                if (archived > 0)
                    logger.LogInformation("Auto-archived {Count} done tickets", archived);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(ex, "Auto-archive pass failed");
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
