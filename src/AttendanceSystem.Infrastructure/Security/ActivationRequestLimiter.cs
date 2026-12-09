using System.Collections.Concurrent;

namespace AttendanceSystem.Infrastructure.Security;

/// <summary>Per-IP brake for anonymous activation request downloads and import attempts.</summary>
public sealed class ActivationRequestLimiter
{
    private sealed record Window(DateTimeOffset StartedAt, int Count);
    private static readonly TimeSpan Period = TimeSpan.FromHours(1);
    private const int MaxPerWindow = 20;
    private readonly ConcurrentDictionary<string, Window> _windows = new(StringComparer.OrdinalIgnoreCase);
    private readonly int _max;

    public ActivationRequestLimiter(int maxPerWindow = MaxPerWindow) => _max = maxPerWindow;

    public bool IsLimited(string? ip)
    {
        var key = ip ?? "unknown";
        if (!_windows.TryGetValue(key, out var window)) return false;
        if (DateTimeOffset.UtcNow - window.StartedAt > Period) { _windows.TryRemove(key, out _); return false; }
        return window.Count >= _max;
    }

    public void Register(string? ip)
    {
        var key = ip ?? "unknown";
        _windows.AddOrUpdate(key, _ => new Window(DateTimeOffset.UtcNow, 1),
            (_, current) => DateTimeOffset.UtcNow - current.StartedAt > Period ? new Window(DateTimeOffset.UtcNow, 1) : current with { Count = current.Count + 1 });
        if (_windows.Count > 5_000)
            foreach (var stale in _windows.Where(x => DateTimeOffset.UtcNow - x.Value.StartedAt > Period).Take(500).Select(x => x.Key).ToArray())
                _windows.TryRemove(stale, out _);
    }
}
