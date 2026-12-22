using System.Collections.Concurrent;
using System.Net;
using System.Net.NetworkInformation;
using System.Threading;
using System.Threading.Tasks;
using AttendanceSystem.Application.Common.Network;
using AttendanceSystem.Application.Common.Network.Discovery;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace AttendanceSystem.UnitTests.DeviceDiscovery;

public class BoundedNetworkDiscoveryTests
{
    private static NetworkInterfaceInfo Interface(string id, string address, int prefix) =>
        new(id, id, OperationalStatus.Up, IPAddress.Parse(address), prefix, true, false);

    [Fact]
    public void ProbeAndTargetLimits_AreSixteenAndTwoHundredFiftySix()
    {
        var provider = new BoundedNetworkDiscovery(NullLogger<BoundedNetworkDiscovery>.Instance);
        Assert.Equal(16, provider.MaxConcurrentProbes);
        Assert.Equal(256, provider.MaxTargetsPerScan);
    }

    [Fact]
    public async Task BehavioralScan_UsesAtMost16SimultaneousProbesAnd256Targets()
    {
        var provider = new ControlledProbeDiscovery();
        var results = await provider.DiscoverAsync(new[]
        {
            Interface("a", "192.168.10.1", 24),
            Interface("b", "192.168.11.1", 24)
        }, CancellationToken.None);
        Assert.Equal(256, provider.Calls);
        Assert.InRange(provider.MaxConcurrent, 2, 16);
        Assert.Equal(256, results.Count());
    }

    [Fact]
    public void Targets_AreGloballyBoundedAndExcludePublicAddresses()
    {
        var provider = new BoundedNetworkDiscovery(NullLogger<BoundedNetworkDiscovery>.Instance);
        var targets = provider.GetAuthorizedTargets(new[]
        {
            Interface("public", "8.8.8.8", 24),
            Interface("large-a", "10.0.0.1", 8),
            Interface("private-b", "192.168.1.10", 24),
            Interface("private-c", "172.16.5.10", 24)
        });
        Assert.Equal(256, targets.Count);
        Assert.DoesNotContain(targets, address => address.Equals(IPAddress.Parse("8.8.8.8")));
        Assert.All(targets, address => Assert.True(SubnetCalculator.IsPrivateOrLinkLocal(address)));
    }

    [Fact]
    public void Targets_NeverScanFullLinkLocalSlash16()
    {
        var provider = new BoundedNetworkDiscovery(NullLogger<BoundedNetworkDiscovery>.Instance);
        var targets = provider.GetAuthorizedTargets(new[] { Interface("link-local", "169.254.5.10", 16) });
        Assert.InRange(targets.Count, 1, 254);
        Assert.All(targets, address =>
        {
            var bytes = address.GetAddressBytes();
            Assert.Equal(169, bytes[0]);
            Assert.Equal(254, bytes[1]);
            Assert.Equal(5, bytes[2]);
        });
    }

    private sealed class ControlledProbeDiscovery() : BoundedNetworkDiscovery(NullLogger<BoundedNetworkDiscovery>.Instance)
    {
        private int _active;
        private int _calls;
        private int _maxConcurrent;

        public int Calls => Volatile.Read(ref _calls);
        public int MaxConcurrent => Volatile.Read(ref _maxConcurrent);

        protected override async Task ProbeCoreAsync(IPAddress target, NetworkInterfaceInfo interfaceInfo,
            ConcurrentBag<NetworkCandidate> candidates, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _calls);
            var active = Interlocked.Increment(ref _active);
            int observed;
            while (active > (observed = Volatile.Read(ref _maxConcurrent)) &&
                   Interlocked.CompareExchange(ref _maxConcurrent, active, observed) != observed) { }
            try
            {
                await Task.Delay(15, cancellationToken);
                candidates.Add(new NetworkCandidate(target, 80, "tcp", interfaceInfo,
                    CandidateType.UnverifiedNetworkDevice, "controlled-fixture"));
            }
            finally
            {
                Interlocked.Decrement(ref _active);
            }
        }
    }
}
