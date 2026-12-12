namespace MarketingKanban.Application.Realtime;

/// <summary>
/// Tells people's open tabs that their bell changed (#95), so they read it again. Never throws: the change
/// is already saved, and tabs also read it again when they come back or reconnect.
/// </summary>
public interface IInboxEvents
{
    Task ChangedAsync(IReadOnlyCollection<Guid> userIds, CancellationToken ct = default);
}

/// <summary>
/// Who got something in their bell during this request (scoped). Sent only after the request succeeded, so a
/// change that rolled back never rings: services commit in their own transactions, after the rows were added.
/// </summary>
public sealed class InboxSignals
{
    private readonly HashSet<Guid> _users = [];

    public void Add(IEnumerable<Guid> userIds)
    {
        lock (_users)
            _users.UnionWith(userIds);
    }

    public IReadOnlyCollection<Guid> TakeAll()
    {
        lock (_users)
        {
            var all = _users.ToList();
            _users.Clear();
            return all;
        }
    }
}
