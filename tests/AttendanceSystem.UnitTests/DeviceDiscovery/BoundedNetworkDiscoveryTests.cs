using System;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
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

    private static BoundedNetworkDiscovery Create(INeighborTableProvider? neighbors = null) =>
        new(NullLogger<BoundedNetworkDiscovery>.Instance, neighbors ?? new EmptyNeighborProvider());

    [Fact]
    public void Limits_AreSixteenConcurrentAndTwoHundredFiftySixTargets()
    {
        var provider = Create();
        Assert.Equal(16, provider.MaxConcurrentProbes);
        Assert.Equal(256, provider.MaxTargetsPerScan);
    }

    [Fact]
    public void Targets_AreGloballyBoundedAndExcludePublicAddresses()
    {
        var provider = Create();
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
        var provider = Create();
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

    [Fact]
    public void Targets_ExcludeLoopback()
    {
        var provider = Create();
        var targets = provider.GetAuthorizedTargets(new[] { Interface("loopback", "127.0.0.1", 8) });
        Assert.DoesNotContain(targets, address => address.Equals(IPAddress.Loopback));
    }

    [Fact]
    public async Task ProbePort_OpenListener_ReturnsConnected()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var outcome = await Create().ProbePortAsync(IPAddress.Loopback, port, null, TimeSpan.FromSeconds(2), CancellationToken.None);
        Assert.Equal(ProbeOutcome.Connected, outcome);
    }

    [Fact]
    public async Task ProbePort_ClosedPort_ReturnsRefused()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();

        var outcome = await Create().ProbePortAsync(IPAddress.Loopback, port, null, TimeSpan.FromSeconds(2), CancellationToken.None);
        Assert.Equal(ProbeOutcome.Refused, outcome);
    }

    [Fact]
    public async Task Discover_Port4370OpenWhile80Closed_ClassifiesPossibleBiometric()
    {
        var target = IPAddress.Parse("192.168.1.5");
        var probe = new FixedProbeDiscovery((address, port) =>
            address.Equals(target) && port == 4370 ? ProbeOutcome.Connected : ProbeOutcome.Refused);

        var results = await probe.DiscoverAsync(
            new[] { Interface("eth0", "192.168.1.100", 24) }, null, CancellationToken.None);

        var candidate = results.Single(c => c.Address.Equals(target));
        Assert.Equal(CandidateType.UnverifiedBiometricCandidate, candidate.Type);
        Assert.Contains(4370, candidate.ObservedOpenPorts);
        Assert.DoesNotContain(80, candidate.ObservedOpenPorts);
        Assert.Contains("zkteco-tcp", candidate.ProtocolHints);
        Assert.Equal(CandidateReachability.Reachable, candidate.Reachability);
    }

    [Fact]
    public async Task Discover_RegisteredDeviceUnreachable_MarkedUnreachable()
    {
        var known = IPAddress.Parse("192.168.1.200");
        var probe = new FixedProbeDiscovery((_, _) => ProbeOutcome.Refused);

        var results = await probe.DiscoverAsync(
            new[] { Interface("eth0", "192.168.1.100", 24) }, new[] { known }, CancellationToken.None);

        var candidate = results.Single(c => c.Address.Equals(known));
        Assert.Equal(CandidateType.UnreachableKnownDevice, candidate.Type);
        Assert.Equal(CandidateReachability.Unreachable, candidate.Reachability);
        Assert.Contains("registered", candidate.EvidenceSources);
    }

    [Fact]
    public async Task Discover_KnownAddressesOutsideAuthorizedSubnet_AreNotProbed()
    {
        var forbidden = new[] { IPAddress.Parse("8.8.8.8"), IPAddress.Parse("10.0.0.7") };
        var probe = new FixedProbeDiscovery((address, _) => forbidden.Contains(address) ? ProbeOutcome.Connected : ProbeOutcome.Refused);
        var results = await probe.DiscoverAsync(
            new[] { Interface("eth0", "192.168.1.100", 24) }, forbidden, CancellationToken.None);
        Assert.DoesNotContain(results, candidate => forbidden.Contains(candidate.Address));
    }

    [Fact]
    public async Task Discover_NeighborAndSubnetOverlap_DeduplicatesToOneCandidate()
    {
        var target = IPAddress.Parse("192.168.1.7");
        var neighbors = new StubNeighborProvider(new NeighborEntry(target, "aa:bb:cc:dd:ee:ff", "eth0", "reachable", "arp"));
        var probe = new FixedProbeDiscovery((address, port) =>
            address.Equals(target) && port == 80 ? ProbeOutcome.Connected : ProbeOutcome.Refused, neighbors);

        var results = await probe.DiscoverAsync(
            new[] { Interface("eth0", "192.168.1.100", 24) }, null, CancellationToken.None);

        Assert.Single(results, c => c.Address.Equals(target));
        var candidate = results.Single(c => c.Address.Equals(target));
        Assert.Equal("aa:bb:cc:dd:ee:ff", candidate.MacAddress);
        Assert.Contains("arp", candidate.EvidenceSources);
        Assert.Contains("tcp-80", candidate.EvidenceSources);
    }

    [Fact]
    public async Task Discover_ConcurrencyStaysWithinSixteen()
    {
        var probe = new SlowCountingProbeDiscovery();
        await probe.DiscoverAsync(
            new[] { Interface("eth0", "192.168.1.100", 24) }, null, CancellationToken.None);
        Assert.InRange(probe.MaxConcurrent, 1, 16);
    }

    [Fact]
    public async Task Discover_Cancellation_PropagatesOperationCanceled()
    {
        var probe = new SlowCountingProbeDiscovery();
        using var cts = new CancellationTokenSource(50);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            probe.DiscoverAsync(new[] { Interface("eth0", "192.168.1.100", 24) }, null, cts.Token));
    }

    [Fact]
    public async Task Discover_DeadlineExpiry_DoesNotReportCompleted()
    {
        // Probes (500 ms each) outlive the 100 ms deadline, so the scan cannot finish; it must
        // surface as cancelled/incomplete, never as a successful exhaustive completion.
        var probe = new DeadlineProbeDiscovery(TimeSpan.FromMilliseconds(100));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            probe.DiscoverAsync(new[] { Interface("eth0", "192.168.1.100", 24) }, null, CancellationToken.None));
    }

    [Fact]
    public async Task Discover_SameAddressOnDifferentInterfaces_YieldsDistinctCandidates()
    {
        var target = IPAddress.Parse("192.168.1.9");
        var probe = new FixedProbeDiscovery((address, port) =>
            address.Equals(target) && port == 80 ? ProbeOutcome.Connected : ProbeOutcome.Refused);

        // Two interfaces sharing the same /29 subnet: the same candidate address is reachable
        // via both and must be reported as two distinct (address, interface) candidates.
        var results = await probe.DiscoverAsync(new[]
        {
            Interface("eth0", "192.168.1.10", 29),
            Interface("eth1", "192.168.1.11", 29)
        }, null, CancellationToken.None);

        var matching = results.Where(c => c.Address.Equals(target)).ToList();
        Assert.Equal(2, matching.Count);
        Assert.Contains(matching, c => c.Interface.Id == "eth0");
        Assert.Contains(matching, c => c.Interface.Id == "eth1");
    }

    // ------------------------------------------------------------------ test doubles

    private sealed class EmptyNeighborProvider : INeighborTableProvider
    {
        public Task<IReadOnlyList<NeighborEntry>> GetNeighborsAsync(CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<NeighborEntry>>(Array.Empty<NeighborEntry>());
    }

    private sealed class StubNeighborProvider(params NeighborEntry[] entries) : INeighborTableProvider
    {
        public Task<IReadOnlyList<NeighborEntry>> GetNeighborsAsync(CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<NeighborEntry>>(entries);
    }

    private sealed class FixedProbeDiscovery : BoundedNetworkDiscovery
    {
        private readonly Func<IPAddress, int, ProbeOutcome> _outcome;

        public FixedProbeDiscovery(Func<IPAddress, int, ProbeOutcome> outcome, INeighborTableProvider? neighbors = null)
            : base(NullLogger<BoundedNetworkDiscovery>.Instance, neighbors ?? new EmptyNeighborProvider())
            => _outcome = outcome;

        public override Task<ProbeOutcome> ProbePortAsync(IPAddress address, int port, IPAddress? sourceAddress, TimeSpan timeout, CancellationToken cancellationToken)
            => Task.FromResult(_outcome(address, port));
    }

    private sealed class SlowCountingProbeDiscovery : BoundedNetworkDiscovery
    {
        private int _active;
        private int _maxConcurrent;

        public int MaxConcurrent => Volatile.Read(ref _maxConcurrent);

        public SlowCountingProbeDiscovery()
            : base(NullLogger<BoundedNetworkDiscovery>.Instance, new EmptyNeighborProvider())
        { }

        public override async Task<ProbeOutcome> ProbePortAsync(IPAddress address, int port, IPAddress? sourceAddress, TimeSpan timeout, CancellationToken cancellationToken)
        {
            var active = Interlocked.Increment(ref _active);
            int observed;
            while (active > (observed = Volatile.Read(ref _maxConcurrent)) &&
                   Interlocked.CompareExchange(ref _maxConcurrent, active, observed) != observed) { }
            try
            {
                await Task.Delay(10, cancellationToken);
                return ProbeOutcome.Refused;
            }
            finally
            {
                Interlocked.Decrement(ref _active);
            }
        }
    }

    private sealed class DeadlineProbeDiscovery : BoundedNetworkDiscovery
    {
        public DeadlineProbeDiscovery(TimeSpan deadline)
            : base(NullLogger<BoundedNetworkDiscovery>.Instance, new EmptyNeighborProvider(),
                  BoundedNetworkDiscovery.DefaultPorts, 16, 256,
                  TimeSpan.FromMilliseconds(500), deadline)
        { }

        public override async Task<ProbeOutcome> ProbePortAsync(IPAddress address, int port, IPAddress? sourceAddress, TimeSpan timeout, CancellationToken cancellationToken)
        {
            await Task.Delay(500, cancellationToken);
            return ProbeOutcome.Refused;
        }
    }
}
