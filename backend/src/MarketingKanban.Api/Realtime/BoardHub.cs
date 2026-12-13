using MarketingKanban.Api.Authorization;
using MarketingKanban.Application.Realtime;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace MarketingKanban.Api.Realtime;

/// <summary>
/// Live board updates (#35) at <c>/api/hubs/boards</c>: a client joins the board it shows and gets
/// <see cref="BoardEvents"/> for it. Joining checks <c>BoardView</c> for that user, fresh from the database.
/// Clients only receive; every change still goes through the REST API and its permission checks.
/// </summary>
[Authorize]
public sealed class BoardHub(BoardViewCheck check, BoardConnections connections) : Hub
{
    public const string Path = "/api/hubs/boards";

    public static string Group(Guid boardId) => $"board:{boardId:N}";

    public override Task OnConnectedAsync()
    {
        connections.Connected(Context, UserId, Context.User is { } user ? AuthCookie.SessionId(user) : null);
        return base.OnConnectedAsync();
    }

    public override Task OnDisconnectedAsync(Exception? exception)
    {
        connections.Disconnected(Context.ConnectionId);
        return base.OnDisconnectedAsync(exception);
    }

    /// <summary>False (and nothing joined) when the caller may not see the board: no hint whether it exists.</summary>
    public async Task<bool> JoinBoard(Guid boardId)
    {
        if (!await check.CanViewAsync(UserId, boardId, Context.ConnectionAborted))
            return false;
        if (!connections.TryJoin(Context.ConnectionId, boardId))
            return false;
        await Groups.AddToGroupAsync(Context.ConnectionId, Group(boardId), Context.ConnectionAborted);
        // Access may have changed between the check and the join: look once more, so a removal can't slip between.
        if (await check.CanViewAsync(UserId, boardId, Context.ConnectionAborted))
            return true;
        await LeaveBoard(boardId);
        return false;
    }

    public async Task LeaveBoard(Guid boardId)
    {
        connections.Left(Context.ConnectionId, boardId);
        await Groups.RemoveFromGroupAsync(Context.ConnectionId, Group(boardId));
    }

    private Guid UserId => Guid.Parse(Context.UserIdentifier
        ?? throw new HubException("Not signed in."));
}
