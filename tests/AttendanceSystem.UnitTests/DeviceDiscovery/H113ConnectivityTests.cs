using System.Net;
using System.Net.NetworkInformation;
using AttendanceSystem.Application.Common.Network;
using AttendanceSystem.Application.Common.Network.Discovery;
using AttendanceSystem.Application.DeviceDiscovery;
using AttendanceSystem.Infrastructure.Persistence;
using AttendanceSystem.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace AttendanceSystem.UnitTests.DeviceDiscovery;

public class H113ConnectivityTests
{
    private static IPAddress Ip(string s) => IPAddress.Parse(s);
    private static NetworkInterfaceInfo Interface(string id = "en0", string address = "192.168.10.172", int prefix = 24, OperationalStatus status = OperationalStatus.Up)
        => new(id, id, status, Ip(address), prefix, false, true);

    [Fact]
    public void MasksAndLocalSubnets()
    {
        Assert.Equal(24, NetworkInterfaceInfo.PrefixFromMask(Ip("255.255.255.0")));
        Assert.Equal(20, NetworkInterfaceInfo.PrefixFromMask(Ip("255.255.240.0")));
        Assert.Equal(-1, NetworkInterfaceInfo.PrefixFromMask(Ip("255.0.255.0")));
        var info = Interface();
        Assert.Equal(NetworkDiagnosticStatus.OK, NetworkDiagnostics.DiagnoseSameNetwork(info, Ip("192.168.10.200")).Status);
        Assert.Equal(NetworkDiagnosticStatus.DifferentSubnet, NetworkDiagnostics.DiagnoseSameNetwork(info, Ip("192.168.11.200")).Status);
        Assert.Null(IpRecommendationEngine.Recommend(info, Ip("192.168.10.200"), 24, Array.Empty<IPAddress>()));
        var ethernet = new NetworkInterfaceInfo("eth", "Ethernet", OperationalStatus.Up, Ip("192.168.10.172"), 24, true, false);
        Assert.Null(IpRecommendationEngine.Recommend(ethernet, Ip("192.168.10.200"), 24, Array.Empty<IPAddress>()));
        Assert.Equal(NetworkDiagnosticStatus.OK, NetworkDiagnostics.DiagnoseSameNetwork(Interface(prefix: 23), Ip("192.168.11.200")).Status);
    }

    [Fact]
    public void MultipleAddressesAndUnavailableInterfaces()
    {
        var info = Interface(address: "169.254.1.5", prefix: 16);
        info.IPv4Addresses.Add(Ip("192.168.10.172")); info.IPv4PrefixLengths.Add(24);
        Assert.Equal(Ip("192.168.10.172"), info.SourceFor(Ip("192.168.10.200")));
        Assert.Equal(NetworkDiagnosticStatus.OK, NetworkDiagnostics.DiagnoseSameNetwork(info, Ip("192.168.10.200")).Status);
        Assert.Null(info.SourceFor(Ip("2001:db8::1")));
        Assert.False(Interface(status: OperationalStatus.Down).CanDiscover);
        Assert.False(Interface(prefix: 0).CanDiscover);
        Assert.False(Interface(address: "8.8.8.8").CanDiscover);
        var probe = new FixtureProbe();
        var targets = probe.GetAuthorizedTargets(new[] { info, Interface("down", "10.10.10.10", status: OperationalStatus.Down) });
        Assert.Contains(Ip("192.168.10.200"), probe.GetAuthorizedTargets(new[] { Interface() }));
        Assert.Contains(Ip("192.168.10.200"), targets);
        Assert.DoesNotContain(targets, t => SubnetCalculator.Contains(Ip("10.10.10.0"), 24, t));
        Assert.DoesNotContain(Ip("192.168.10.172"), targets);
        Assert.InRange(targets.Count, 1, 256);
    }

    [Fact]
    public async Task AuthorizationPersistsAcrossScopes()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        await using (var db = new AppDbContext(options))
        {
            var service = new DiscoverySettingsService(db);
            await service.SaveAsync(new SaveDiscoverySettingsRequest { AuthorizedInterfaceIds = new[] { "en0", "en0" } });
            await service.RecordScanStateAsync("Scanning", null, 0);
        }
        await using (var db = new AppDbContext(options))
        {
            var saved = await new DiscoverySettingsService(db).GetAsync();
            Assert.Equal(new[] { "en0" }, saved.AuthorizedInterfaceIds);
            Assert.DoesNotContain("en1", saved.AuthorizedInterfaceIds);
        }
    }

    [Fact]
    public async Task CorrectSourceAndProgress()
    {
        var iface = Interface(address: "10.1.1.2", prefix: 30);
        iface.IPv4Addresses.Add(Ip("192.168.10.172")); iface.IPv4PrefixLengths.Add(24);
        var probe = new FixtureProbe();
        var progress = new List<int>();
        var batch = await probe.DiscoverBatchAsync(new[] { iface }, new[] { Ip("192.168.10.200") }, CancellationToken.None,
            (done, total) => { Assert.InRange(done, 0, total); if (done > 0) progress.Add(done); });
        Assert.True(batch.Completed);
        Assert.Contains(batch.Candidates, c => c.Address.Equals(Ip("192.168.10.200")) && c.ObservedOpenPorts.Contains(4370));
        Assert.Equal(Enumerable.Range(1, progress.Count), progress);
    }

    [Fact]
    public async Task TimeoutAndCancellationRetainActualProgress()
    {
        var iface = Interface(prefix: 28);
        var monitor = new Mock<INetworkInterfaceMonitor>();
        monitor.Setup(m => m.GetActiveInterfaces()).Returns(new[] { iface });
        using var coordinator = new DiscoveryCoordinator(NullLogger<DiscoveryCoordinator>.Instance, monitor.Object,
            new[] { new FixtureProbe(TimeSpan.FromMilliseconds(100), 50) });
        Assert.True((await coordinator.StartScanAsync(new[] { iface }, CancellationToken.None)).Success);
        await WaitTerminal(coordinator);
        Assert.Equal(ScanState.Incomplete, coordinator.GetScanStatus().State);
        Assert.InRange(coordinator.GetScanStatus().Progress, 1, 99);

        using var cancelled = new DiscoveryCoordinator(NullLogger<DiscoveryCoordinator>.Instance, monitor.Object,
            new[] { new FixtureProbe(TimeSpan.FromSeconds(5), 100) });
        Assert.True((await cancelled.StartScanAsync(new[] { iface }, CancellationToken.None)).Success);
        Assert.False((await cancelled.StartScanAsync(new[] { iface }, CancellationToken.None)).Success);
        await Task.Delay(150);
        await cancelled.CancelScanAsync();
        await WaitTerminal(cancelled);
        Assert.Equal(ScanState.Cancelled, cancelled.GetScanStatus().State);
    }

    private static async Task WaitTerminal(DiscoveryCoordinator coordinator)
    {
        for (var i = 0; i < 200 && coordinator.GetScanStatus().State == ScanState.Scanning; i++) await Task.Delay(10);
        Assert.NotEqual(ScanState.Scanning, coordinator.GetScanStatus().State);
    }

    private sealed class EmptyNeighbors : INeighborTableProvider
    {
        public Task<IReadOnlyList<NeighborEntry>> GetNeighborsAsync(CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<NeighborEntry>>(Array.Empty<NeighborEntry>());
    }

    private sealed class FixtureProbe : BoundedNetworkDiscovery
    {
        private readonly int _delay;
        public FixtureProbe(TimeSpan? deadline = null, int delay = 0)
            : base(NullLogger<BoundedNetworkDiscovery>.Instance, new EmptyNeighbors(),
                new[] { 4370, 80, 443 }, 16, 256, TimeSpan.FromSeconds(1), deadline ?? TimeSpan.FromSeconds(5)) => _delay = delay;
        public override async Task<ProbeOutcome> ProbePortAsync(IPAddress address, int port, IPAddress? sourceAddress, TimeSpan timeout, CancellationToken cancellationToken)
        {
            if (_delay > 0) await Task.Delay(_delay, cancellationToken);
            if (address.Equals(Ip("192.168.10.200")))
            {
                Assert.Equal(Ip("192.168.10.172"), sourceAddress);
                if (port == 4370) return ProbeOutcome.Connected;
            }
            return ProbeOutcome.Refused;
        }
    }
}
