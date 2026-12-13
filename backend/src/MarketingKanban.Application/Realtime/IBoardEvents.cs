using MarketingKanban.Application.Tickets;

namespace MarketingKanban.Application.Realtime;

/// <summary>
/// Live board updates (business-rules#Live updates, #35), sent after the change is saved. Implementations
/// never throw: a failed broadcast must not fail the request that made the change (clients also reload
/// when they come back to the tab or reconnect).
/// </summary>
public interface IBoardEvents
{
    /// <summary>A ticket was created or changed: the card as the board list shows it (no description, no watchers).</summary>
    Task TicketChangedAsync(TicketDto card, CancellationToken ct = default);

    /// <summary><paramref name="deletedBy"/> lets that person's own tabs skip the "was deleted" notice.</summary>
    Task TicketDeletedAsync(Guid boardId, Guid ticketId, Guid deletedBy, CancellationToken ct = default);

    /// <summary>More than single tickets changed (columns, labels, members, a re-ordered column): clients reload the board.</summary>
    Task BoardChangedAsync(Guid boardId, CancellationToken ct = default);

    /// <summary>What this user may see may have changed (left a board, demoted, disabled): their live boards are checked again.</summary>
    Task AccessChangedAsync(Guid userId, CancellationToken ct = default);

    /// <summary>
    /// Sessions of this user ended (logout, new password, disabled): live connections opened with a session
    /// that no longer holds are closed, so a tab left signed in stops hearing anything.
    /// </summary>
    Task SessionsEndedAsync(Guid userId, CancellationToken ct = default);
}
