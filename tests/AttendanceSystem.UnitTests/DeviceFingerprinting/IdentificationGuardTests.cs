using System;
using System.Threading;
using System.Threading.Tasks;
using AttendanceSystem.Application.DeviceFingerprinting;
using AttendanceSystem.Infrastructure.DeviceFingerprinting;
using Xunit;

namespace AttendanceSystem.UnitTests.DeviceFingerprinting;

public class IdentificationGuardTests
{
    private static DeviceFingerprint Fingerprint() => new(
        "192.168.1.5", "eth0", IdentificationState.NetworkCandidate, IdentificationConfidence.Low,
        null, null, null, null, null, null, Array.Empty<string>(), Array.Empty<DeviceEvidence>(),
        Array.Empty<string>(), null, null, DateTime.UtcNow);

    [Fact]
    public async Task PerDestinationLimit_RejectsRepeatRequestsWithRetryAfter()
    {
        var guard = new IdentificationGuard(2, 100, TimeSpan.FromMinutes(1), 10, TimeSpan.FromMinutes(1), 10, () => DateTimeOffset.UtcNow);

        Assert.True((await guard.TryAcquireAsync("user", "192.168.1.5", CancellationToken.None)).Acquired);
        guard.Release();
        Assert.True((await guard.TryAcquireAsync("user", "192.168.1.5", CancellationToken.None)).Acquired);
        guard.Release();

        var third = await guard.TryAcquireAsync("user", "192.168.1.5", CancellationToken.None);

        Assert.False(third.Acquired);
        Assert.True(third.RetryAfter > TimeSpan.Zero);
    }

    [Fact]
    public async Task PerUserLimit_RejectsAcrossDestinations()
    {
        var guard = new IdentificationGuard(100, 2, TimeSpan.FromMinutes(1), 10, TimeSpan.FromMinutes(1), 10, () => DateTimeOffset.UtcNow);

        Assert.True((await guard.TryAcquireAsync("admin-1", "192.168.1.5", CancellationToken.None)).Acquired);
        guard.Release();
        Assert.True((await guard.TryAcquireAsync("admin-1", "192.168.1.6", CancellationToken.None)).Acquired);
        guard.Release();

        var third = await guard.TryAcquireAsync("admin-1", "192.168.1.7", CancellationToken.None);

        Assert.False(third.Acquired);
        Assert.True((await guard.TryAcquireAsync("admin-2", "192.168.1.7", CancellationToken.None)).Acquired);
    }

    [Fact]
    public async Task GlobalConcurrency_RejectsWhenSaturatedAndRecoversAfterRelease()
    {
        var guard = new IdentificationGuard(100, 100, TimeSpan.FromMinutes(1), 1, TimeSpan.FromMinutes(1), 10, () => DateTimeOffset.UtcNow);

        var first = await guard.TryAcquireAsync("user", "192.168.1.5", CancellationToken.None);
        Assert.True(first.Acquired);
        var second = await guard.TryAcquireAsync("user", "192.168.1.6", CancellationToken.None);
        Assert.False(second.Acquired);

        guard.Release();
        var third = await guard.TryAcquireAsync("user", "192.168.1.6", CancellationToken.None);
        Assert.True(third.Acquired);
    }

    [Fact]
    public void Cache_StoresAndExpires()
    {
        var now = DateTimeOffset.UtcNow;
        var guard = new IdentificationGuard(100, 100, TimeSpan.FromMinutes(1), 10, TimeSpan.FromMinutes(2), 10, () => now);
        var fingerprint = Fingerprint();

        guard.StoreCache("eth0|192.168.1.5|4370", fingerprint);

        Assert.True(guard.TryGetCached("eth0|192.168.1.5|4370", out var cached));
        Assert.Same(fingerprint, cached);

        now = now.AddMinutes(3);
        Assert.False(guard.TryGetCached("eth0|192.168.1.5|4370", out _));
    }
}
