using System.Collections.Concurrent;

namespace AttendanceSystem.Infrastructure.Security;

/// <summary>
/// Throttles owner activation/renewal attempts per client key (IP for anonymous activation, user id for an
/// authenticated renewal). Five failures in fifteen minutes blocks further attempts. In-memory only: restarting
/// the API clears the brake, and the BCrypt work factor remains the primary brute-force cost.
/// </summary>
public sealed class OwnerActivationLimiter
{
    private sealed record Attempt(int Failures, DateTimeOffset LastFailure);

    private static readonly TimeSpan Window = TimeSpan.FromMinutes(15);
    private const int DefaultMaxFailures = 5;
    private readonly ConcurrentDictionary<string, Attempt> _attempts = new(StringComparer.OrdinalIgnoreCase);
    private readonly int _maxFailures;

    public OwnerActivationLimiter(int maxFailures = DefaultMaxFailures) => _maxFailures = Math.Max(1, maxFailures);

    public bool IsBlocked(string key)
    {
        if (!_attempts.TryGetValue(key, out var attempt)) return false;
        if (DateTimeOffset.UtcNow - attempt.LastFailure > Window) { _attempts.TryRemove(key, out _); return false; }
        return attempt.Failures >= _maxFailures;
    }

    public void RegisterFailure(string key)
    {
        _attempts.AddOrUpdate(key, _ => new Attempt(1, DateTimeOffset.UtcNow),
            (_, current) => new Attempt(current.Failures + 1, DateTimeOffset.UtcNow));
        if (_attempts.Count > 5_000)
            foreach (var stale in _attempts.Where(x => DateTimeOffset.UtcNow - x.Value.LastFailure > Window).Take(500).Select(x => x.Key).ToArray())
                _attempts.TryRemove(stale, out _);
    }

    public void Reset(string key) => _attempts.TryRemove(key, out _);
}
