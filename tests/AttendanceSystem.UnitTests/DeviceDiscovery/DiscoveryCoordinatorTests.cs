using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Threading;
using System.Threading.Tasks;
using AttendanceSystem.Application.DeviceDiscovery;
using AttendanceSystem.Application.Common.Network;
using AttendanceSystem.Application.Common.Network.Discovery;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace AttendanceSystem.UnitTests.DeviceDiscovery;

public class DiscoveryCoordinatorTests
{
    private static NetworkInterfaceInfo TestInterface() =>
        new("eth0", "Ethernet", OperationalStatus.Up, IPAddress.Parse("192.168.1.100"), 24, true, false);

    private static Mock<INetworkInterfaceMonitor> MockMonitor()
    {
        var mock = new Mock<INetworkInterfaceMonitor>();
        mock.Setup(m => m.GetActiveInterfaces()).Returns(new[] { TestInterface() });
        return mock;
    }

    [Fact]
    public async Task StartScan_WithValidInterfaces_ReturnsSuccess()
    {
        var mockProvider = new Mock<IDiscoveryProvider>();
        mockProvider.Setup(p => p.DiscoverAsync(It.IsAny<NetworkInterfaceInfo>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[]
            {
                new NetworkCandidate(IPAddress.Loopback, 80, "tcp", TestInterface(), CandidateType.UnverifiedNetworkDevice)
            });

        var coordinator = new DiscoveryCoordinator(
            NullLogger<DiscoveryCoordinator>.Instance,
            MockMonitor().Object,
            new[] { mockProvider.Object });

        var result = await coordinator.StartScanAsync(MockMonitor().Object.GetActiveInterfaces(), CancellationToken.None);
        Assert.True(result.Success);
    }

    [Fact]
    public async Task CancelScan_DuringActiveScan_SetsCancelledStatus()
    {
        var slowProvider = new SlowDiscoveryProvider();
        var coordinator = new DiscoveryCoordinator(
            NullLogger<DiscoveryCoordinator>.Instance,
            MockMonitor().Object,
            new[] { slowProvider });

        await coordinator.StartScanAsync(MockMonitor().Object.GetActiveInterfaces(), CancellationToken.None);
        await Task.Delay(200); // let the scan start in background
        coordinator.CancelScanAsync();
        await Task.Delay(200); // let the cancel propagate

        Assert.Equal(ScanState.Cancelled, coordinator.GetScanStatus().State);
    }

    [Fact]
    public async Task GetScanResults_AfterCompletedScan_ReturnsCandidates()
    {
        var mockProvider = new Mock<IDiscoveryProvider>();
        mockProvider.Setup(p => p.DiscoverAsync(It.IsAny<NetworkInterfaceInfo>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[]
            {
                new NetworkCandidate(IPAddress.Parse("192.168.1.5"), 80, "tcp", TestInterface(), CandidateType.UnverifiedNetworkDevice)
            });

        var monitor = MockMonitor();
        var coordinator = new DiscoveryCoordinator(
            NullLogger<DiscoveryCoordinator>.Instance,
            monitor.Object,
            new[] { mockProvider.Object });

        await coordinator.StartScanAsync(monitor.Object.GetActiveInterfaces(), CancellationToken.None);
        // Wait for background scan to complete
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (coordinator.GetScanStatus().State == ScanState.Scanning && sw.ElapsedMilliseconds < 5000)
            await Task.Delay(50);

        var results = coordinator.GetScanResults().ToList();
        Assert.NotEmpty(results);
        Assert.Equal("192.168.1.5", results[0].Address.ToString());
    }

    [Fact]
    public void OverlappingScan_ReturnsError()
    {
        var slowProvider = new SlowDiscoveryProvider();
        var monitor = MockMonitor();
        var coordinator = new DiscoveryCoordinator(
            NullLogger<DiscoveryCoordinator>.Instance,
            monitor.Object,
            new[] { slowProvider });

        coordinator.StartScanAsync(monitor.Object.GetActiveInterfaces(), CancellationToken.None).GetAwaiter().GetResult();
        var result = coordinator.StartScanAsync(monitor.Object.GetActiveInterfaces(), CancellationToken.None).GetAwaiter().GetResult();
        Assert.False(result.Success);
        Assert.Contains("already in progress", result.Message);
    }

    private sealed class SlowDiscoveryProvider : IDiscoveryProvider
    {
        public Task<IEnumerable<NetworkCandidate>> DiscoverAsync(
            NetworkInterfaceInfo interfaceInfo, CancellationToken cancellationToken)
        {
            return Task.Run(async () =>
            {
                await Task.Delay(5000, cancellationToken);
                return (IEnumerable<NetworkCandidate>)System.Array.Empty<NetworkCandidate>();
            }, cancellationToken);
        }
    }
}
