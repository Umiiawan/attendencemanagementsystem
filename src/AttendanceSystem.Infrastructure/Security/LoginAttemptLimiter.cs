using System.Collections.Concurrent;

namespace AttendanceSystem.Infrastructure.Security;

/// <summary>
/// In-memory login throttle. Blocks a username+IP pair after repeated failures for a cool-down window.
/// Restarting the API clears the counters; this is a brute-force brake, not a distributed account lockout.
/// </summary>
public sealed class LoginAttemptLimiter
{
    private sealed record Attempt(int Failures, DateTimeOffset LastFailure);

    private static readonly TimeSpan Window = TimeSpan.FromMinutes(15);
    private static readonly int MaxFailures = 5;
    private readonly ConcurrentDictionary<string, Attempt> _attempts = new(StringComparer.OrdinalIgnoreCase);

    public bool IsBlocked(string username, string? ip)
    {
        var key = Key(username, ip);
        if (!_attempts.TryGetValue(key, out var attempt)) return false;
        if (DateTimeOffset.UtcNow - attempt.LastFailure > Window) { _attempts.TryRemove(key, out _); return false; }
        return attempt.Failures >= MaxFailures;
    }

    public void RegisterFailure(string username, string? ip)
    {
        var key = Key(username, ip);
        _attempts.AddOrUpdate(key, _ => new Attempt(1, DateTimeOffset.UtcNow),
            (_, current) => new Attempt(current.Failures + 1, DateTimeOffset.UtcNow));
        if (_attempts.Count > 10_000)
            foreach (var stale in _attempts.Where(x => DateTimeOffset.UtcNow - x.Value.LastFailure > Window).Take(1000).Select(x => x.Key).ToArray())
                _attempts.TryRemove(stale, out _);
    }

    public void Reset(string username, string? ip) => _attempts.TryRemove(Key(username, ip), out _);

    private static string Key(string username, string? ip) => $"{username.Trim().ToLowerInvariant()}|{ip ?? "unknown"}";
}
