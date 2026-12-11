using System.Collections.Concurrent;

namespace MarketingKanban.Api.Realtime;

/// <summary>
/// Which open hub connection belongs to whom and watches which boards, so a change in someone's access
/// can take them off boards at once (business-rules#Live updates). In memory: one API instance (the
/// deployment runs one); several would need a backplane and a shared registry (technical-debt).
/// </summary>
public sealed class BoardConnections
{
    private sealed record Connection(Guid UserId, ConcurrentDictionary<Guid, byte> Boards);

    /// <summary>A tab shows one board; this leaves room for a few without letting one connection join everything.</summary>
    public const int MaxBoardsPerConnection = 20;

    private readonly ConcurrentDictionary<string, Connection> _connections = new();

    public void Connected(string connectionId, Guid userId) => _connections[connectionId] = new Connection(userId, new());

    public void Disconnected(string connectionId) => _connections.TryRemove(connectionId, out _);

    /// <summary>False when the connection already follows <see cref="MaxBoardsPerConnection"/> other boards.</summary>
    public bool TryJoin(string connectionId, Guid boardId)
    {
        if (!_connections.TryGetValue(connectionId, out var c))
            return false;
        lock (c)
        {
            if (!c.Boards.ContainsKey(boardId) && c.Boards.Count >= MaxBoardsPerConnection)
                return false;
            c.Boards[boardId] = 0;
            return true;
        }
    }

    public void Left(string connectionId, Guid boardId)
    {
        if (_connections.TryGetValue(connectionId, out var c))
            c.Boards.TryRemove(boardId, out _);
    }

    /// <summary>This user's connections with the boards each one watches.</summary>
    public IReadOnlyList<(string ConnectionId, IReadOnlyList<Guid> Boards)> Of(Guid userId) =>
        _connections.Where(kv => kv.Value.UserId == userId)
            .Select(kv => (kv.Key, (IReadOnlyList<Guid>)kv.Value.Boards.Keys.ToList()))
            .ToList();
}
