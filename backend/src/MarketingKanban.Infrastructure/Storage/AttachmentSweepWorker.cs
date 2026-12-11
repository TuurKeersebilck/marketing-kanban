using MarketingKanban.Application.Attachments;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace MarketingKanban.Infrastructure.Storage;

/// <summary>Runs the attachment sweep shortly after start, then once a day. A failing pass is logged and the loop goes on.</summary>
public sealed class AttachmentSweepWorker(IServiceScopeFactory scopes, ILogger<AttachmentSweepWorker> logger) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromDays(1);
    private static readonly TimeSpan FirstRun = TimeSpan.FromMinutes(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(FirstRun, stoppingToken);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        using var timer = new PeriodicTimer(Interval);
        do
        {
            try
            {
                using var scope = scopes.CreateScope();
                await scope.ServiceProvider.GetRequiredService<AttachmentSweeper>().SweepAsync(stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(ex, "Attachment sweep failed");
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
