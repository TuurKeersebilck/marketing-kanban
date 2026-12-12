using System.Collections.Concurrent;

namespace MarketingKanban.Application.Auth;

/// <summary>
/// Failed logins per email, in memory (one API instance; a restart resets it, which is acceptable).
/// Per-IP limiting is the API's rate limiter; this one stops slow guessing at one account from many IPs.
/// Tradeoff: someone who knows an email can block its login for the window by failing on purpose.
/// </summary>
public sealed class LoginThrottle(TimeProvider time)
{
    public const int MaxFailures = 5;
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(15);

    private sealed record Entry(int Failures, DateTimeOffset WindowStart);
    private readonly ConcurrentDictionary<string, Entry> _entries = new();

    public bool IsBlocked(string normalizedEmail) =>
        _entries.TryGetValue(normalizedEmail, out var e) && !Expired(e) && e.Failures >= MaxFailures;

    public void RegisterFailure(string normalizedEmail)
    {
        _entries.AddOrUpdate(normalizedEmail,
            _ => new Entry(1, time.GetUtcNow()),
            (_, e) => Expired(e) ? new Entry(1, time.GetUtcNow()) : e with { Failures = e.Failures + 1 });

        // Keep the dictionary from growing without bound under a spray of random emails.
        if (_entries.Count > 10_000)
            foreach (var (key, entry) in _entries)
                if (Expired(entry)) _entries.TryRemove(key, out _);
    }

    public void Reset(string normalizedEmail) => _entries.TryRemove(normalizedEmail, out _);

    private bool Expired(Entry e) => time.GetUtcNow() - e.WindowStart >= Window;
}
