namespace AttendanceSystem.Infrastructure.Security;

/// <summary>Bounded, atomic, process-local admission throttle. Reservations occur before password verification.</summary>
public sealed class LoginAttemptLimiter
{
    private sealed record Attempt(int Count, DateTimeOffset Expires);
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(15);
    private const int Capacity = 10_000;
    private readonly object _gate = new();
    private readonly Dictionary<string, Attempt> _attempts = new(StringComparer.OrdinalIgnoreCase);

    public bool TryBeginAttempt(string username, string? ip)
    {
        lock (_gate)
        {
            var now = DateTimeOffset.UtcNow;
            var keys = Keys(username, ip);
            if (_attempts.Count >= Capacity - keys.Length)
                foreach (var stale in _attempts.Where(x => x.Value.Expires <= now).Select(x => x.Key).ToArray())
                    _attempts.Remove(stale);
            if (_attempts.Count + keys.Count(k => !_attempts.ContainsKey(k.Key)) > Capacity ||
                keys.Any(k => Count(k.Key, now) >= k.Limit)) return false;
            foreach (var k in keys) Increment(k.Key, now);
            return true;
        }
    }

    // Compatibility inspection used by existing fixtures; production admission is atomic above.
    public bool IsBlocked(string username, string? ip)
    {
        lock (_gate)
        {
            var now = DateTimeOffset.UtcNow;
            return Keys(username, ip).Any(k => Count(k.Key, now) >= k.Limit);
        }
    }

    public void RegisterFailure(string username, string? ip) => TryBeginAttempt(username, ip);

    public void Reset(string username, string? ip)
    {
        lock (_gate) _attempts.Remove(Keys(username, ip)[0].Key);
    }

    private int Count(string key, DateTimeOffset now) =>
        _attempts.TryGetValue(key, out var value) && value.Expires > now ? value.Count : 0;

    private void Increment(string key, DateTimeOffset now)
    {
        var count = Count(key, now);
        _attempts[key] = new Attempt(count + 1, count == 0 ? now.Add(Window) : _attempts[key].Expires);
    }

    private static (string Key, int Limit)[] Keys(string username, string? ip)
    {
        var user = username.Trim().ToLowerInvariant();
        var address = ip ?? "unknown";
        return [($"pair:{user.Length}:{user}:{address}", 5), ($"account:{user}", 20), ($"ip:{address}", 50)];
    }
}
