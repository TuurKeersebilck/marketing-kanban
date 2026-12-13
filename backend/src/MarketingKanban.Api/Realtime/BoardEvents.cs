using MarketingKanban.Application.Realtime;
using MarketingKanban.Application.Tickets;
using Microsoft.AspNetCore.SignalR;

namespace MarketingKanban.Api.Realtime;

/// <summary>
/// Sends <see cref="IBoardEvents"/> to the board's group. Client messages: <c>ticketChanged(card)</c>,
/// <c>ticketDeleted(boardId, ticketId, deletedBy)</c>, <c>boardChanged(boardId)</c> and <c>boardAccessLost(boardId)</c>.
/// A failure is logged, never thrown: the change itself is already saved.
/// </summary>
public sealed class BoardEvents(IHubContext<BoardHub> hub, BoardConnections connections, LiveSessions sessions,
    IServiceScopeFactory scopes, ILogger<BoardEvents> logger) : IBoardEvents
{
    public Task TicketChangedAsync(TicketDto card, CancellationToken ct = default) =>
        SendAsync(card.BoardId, "ticketChanged", card);

    public Task TicketDeletedAsync(Guid boardId, Guid ticketId, Guid deletedBy, CancellationToken ct = default) =>
        SendAsync(boardId, "ticketDeleted", new { boardId, ticketId, deletedBy });

    public Task BoardChangedAsync(Guid boardId, CancellationToken ct = default) =>
        SendAsync(boardId, "boardChanged", new { boardId });

    public async Task AccessChangedAsync(Guid userId, CancellationToken ct = default)
    {
        try
        {
            var mine = connections.Of(userId);
            if (mine.Count == 0)
                return;
            // Its own scope: the caller's DbContext may hold the change being checked in a state of its own.
            using var scope = scopes.CreateScope();
            var check = scope.ServiceProvider.GetRequiredService<BoardViewCheck>();
            foreach (var (connectionId, boards) in mine)
                foreach (var boardId in boards)
                {
                    if (await check.CanViewAsync(userId, boardId, CancellationToken.None))
                        continue;
                    connections.Left(connectionId, boardId);
                    await hub.Groups.RemoveFromGroupAsync(connectionId, BoardHub.Group(boardId));
                    await hub.Clients.Client(connectionId).SendAsync("boardAccessLost", new { boardId });
                }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Checking live boards of user {UserId} failed", userId);
        }
    }

    public async Task SessionsEndedAsync(Guid userId, CancellationToken ct = default)
    {
        try
        {
            await sessions.CloseEndedAsync(userId, CancellationToken.None);
        }
        catch (Exception ex)
        {
            // The sweep (LiveSessionSweepWorker) closes them within minutes.
            logger.LogError(ex, "Closing live connections of user {UserId} failed", userId);
        }
    }

    private async Task SendAsync(Guid boardId, string method, object payload)
    {
        try
        {
            await hub.Clients.Group(BoardHub.Group(boardId)).SendAsync(method, payload);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Live update {Method} for board {BoardId} failed", method, boardId);
        }
    }
}
