namespace MarketingKanban.Api.Realtime;

/// <summary>
/// Every few minutes, closes live connections whose session ended without a request that says so: one that
/// expired from idleness, or one that opened just as its session was ended. A failing pass is logged and the
/// loop goes on.
/// </summary>
public sealed class LiveSessionSweepWorker(LiveSessions sessions, ILogger<LiveSessionSweepWorker> logger) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await sessions.CloseEndedAsync(null, stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(ex, "Closing live connections of ended sessions failed");
            }
        }
    }
}
