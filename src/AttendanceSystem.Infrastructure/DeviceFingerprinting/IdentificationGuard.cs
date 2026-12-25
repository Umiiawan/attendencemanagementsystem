using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AttendanceSystem.Application.DeviceFingerprinting;

namespace AttendanceSystem.Infrastructure.DeviceFingerprinting;

/// <summary>
/// In-memory, bounded identification guard. State is capped to prevent unbounded growth: per-key
/// sliding-window queues are pruned and the key dictionaries are periodically swept.
/// </summary>
public sealed class IdentificationGuard : IIdentificationGuard
{
    private readonly int _perDestinationLimit;
    private readonly int _perUserLimit;
    private readonly TimeSpan _window;
    private readonly TimeSpan _cacheTtl;
    private readonly int _cacheMax;
    private readonly Func<DateTimeOffset> _now;
    private readonly SemaphoreSlim _global;
    private readonly ConcurrentDictionary<string, ConcurrentQueue<DateTimeOffset>> _destinations = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, ConcurrentQueue<DateTimeOffset>> _users = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, (DeviceFingerprint Fingerprint, DateTimeOffset Expires)> _cache = new(StringComparer.Ordinal);

    public IdentificationGuard()
        : this(perDestinationLimit: 8, perUserLimit: 20, window: TimeSpan.FromMinutes(1),
               globalLimit: 2, cacheTtl: TimeSpan.FromMinutes(2), cacheMax: 512, now: () => DateTimeOffset.UtcNow)
    { }

    public IdentificationGuard(int perDestinationLimit, int perUserLimit, TimeSpan window, int globalLimit,
        TimeSpan cacheTtl, int cacheMax, Func<DateTimeOffset> now)
    {
        _perDestinationLimit = perDestinationLimit;
        _perUserLimit = perUserLimit;
        _window = window;
        _cacheTtl = cacheTtl;
        _cacheMax = cacheMax;
        _now = now;
        _global = new SemaphoreSlim(globalLimit, globalLimit);
    }

    public async Task<IdentificationPermit> TryAcquireAsync(string userKey, string destinationKey, CancellationToken cancellationToken)
    {
        var now = _now();
        if (!TryHit(_destinations, destinationKey, _perDestinationLimit, now, out var destinationRetry))
            return new IdentificationPermit(false, destinationRetry);
        if (!TryHit(_users, userKey, _perUserLimit, now, out var userRetry))
            return new IdentificationPermit(false, userRetry);
        if (!await _global.WaitAsync(TimeSpan.Zero, cancellationToken))
            return new IdentificationPermit(false, TimeSpan.FromSeconds(1));
        return new IdentificationPermit(true, TimeSpan.Zero);
    }

    public void Release() => _global.Release();

    public bool TryGetCached(string cacheKey, out DeviceFingerprint fingerprint)
    {
        fingerprint = null!;
        if (!_cache.TryGetValue(cacheKey, out var entry)) return false;
        if (entry.Expires <= _now())
        {
            _cache.TryRemove(cacheKey, out _);
            return false;
        }
        fingerprint = entry.Fingerprint;
        return true;
    }

    public void StoreCache(string cacheKey, DeviceFingerprint fingerprint)
    {
        if (_cache.Count >= _cacheMax)
        {
            foreach (var pair in _cache.Where(p => p.Value.Expires <= _now()).Take(64))
                _cache.TryRemove(pair.Key, out _);
            if (_cache.Count >= _cacheMax && _cache.Keys.FirstOrDefault() is { } first)
                _cache.TryRemove(first, out _);
        }
        _cache[cacheKey] = (fingerprint, _now() + _cacheTtl);
    }

    private bool TryHit(ConcurrentDictionary<string, ConcurrentQueue<DateTimeOffset>> store, string key, int limit,
        DateTimeOffset now, out TimeSpan retryAfter)
    {
        retryAfter = TimeSpan.Zero;
        if (store.Count >= 4096)
        {
            foreach (var stale in store.Where(p => !p.Value.TryPeek(out var oldest) || now - oldest > _window).Take(256))
                store.TryRemove(stale.Key, out _);
            if (store.Count >= 4096 && !store.ContainsKey(key))
            {
                retryAfter = _window;
                return false;
            }
        }

        var queue = store.GetOrAdd(key, _ => new ConcurrentQueue<DateTimeOffset>());
        while (queue.TryPeek(out var oldest) && now - oldest > _window)
            queue.TryDequeue(out _);

        if (queue.Count >= limit)
        {
            queue.TryPeek(out var oldest);
            retryAfter = oldest + _window - now;
            if (retryAfter < TimeSpan.FromSeconds(1)) retryAfter = TimeSpan.FromSeconds(1);
            return false;
        }

        queue.Enqueue(now);
        return true;
    }
}
