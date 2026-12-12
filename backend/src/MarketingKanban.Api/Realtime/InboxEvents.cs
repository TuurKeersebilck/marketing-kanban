using MarketingKanban.Application.Realtime;
using Microsoft.AspNetCore.SignalR;

namespace MarketingKanban.Api.Realtime;

/// <summary>
/// Sends <c>inboxChanged</c> to every connection of these users (#95), on the board hub they already have
/// open. No content: the client reads its bell again, through the API and its checks.
/// </summary>
public sealed class InboxEvents(IHubContext<BoardHub> hub, ILogger<InboxEvents> logger) : IInboxEvents
{
    public async Task ChangedAsync(IReadOnlyCollection<Guid> userIds, CancellationToken ct = default)
    {
        if (userIds.Count == 0)
            return;
        try
        {
            await hub.Clients.Users(userIds.Select(u => u.ToString()).ToList()).SendAsync("inboxChanged", CancellationToken.None);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Live inbox update for {Count} users failed", userIds.Count);
        }
    }
}

/// <summary>
/// Rings the bells collected in <see cref="InboxSignals"/> once the request succeeded: by then the service has
/// committed. A failed request rolled its rows back, so nothing is sent. Not awaited: the response doesn't
/// wait on the hub (<see cref="InboxEvents"/> is a singleton that logs its own failures).
/// </summary>
public sealed class InboxSignalMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context, InboxSignals signals, IInboxEvents events)
    {
        await next(context);
        var users = signals.TakeAll();
        if (users.Count > 0 && context.Response.StatusCode is >= 200 and < 300)
            _ = events.ChangedAsync(users, CancellationToken.None);
    }
}
