using System;
using System.Threading;
using System.Threading.Tasks;

namespace AttendanceSystem.Application.DeviceFingerprinting;

public sealed record IdentificationPermit(bool Acquired, TimeSpan RetryAfter);

/// <summary>
/// Bound on read-only identification work: per-destination and per-administrator rate limits, a
/// global concurrency limit, and a short-lived bounded evidence cache to avoid repeated handshakes.
/// </summary>
public interface IIdentificationGuard
{
    Task<IdentificationPermit> TryAcquireAsync(string userKey, string destinationKey, CancellationToken cancellationToken);

    void Release();

    bool TryGetCached(string cacheKey, out DeviceFingerprint fingerprint);

    void StoreCache(string cacheKey, DeviceFingerprint fingerprint);
}
