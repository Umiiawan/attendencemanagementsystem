using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Net.NetworkInformation;
using System.Reactive;
using System.Reactive.Subjects;
using System.Threading;
using System.Threading.Tasks;
using AttendanceSystem.Application.Common.Network;
using AttendanceSystem.Application.Common.Network.Discovery;
using NetChange = AttendanceSystem.Application.Common.Network.NetworkChange;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AttendanceSystem.IntegrationTests.DeviceDiscovery;

public class DiscoveryApiTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> _factory;
    private readonly HttpClient _client;

    public DiscoveryApiTests(WebApplicationFactory<Program> factory)
    {
        _factory = factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureServices(services =>
            {
                services.AddSingleton<INetworkInterfaceMonitor>(new MockNetworkInterfaceMonitor());
                services.AddSingleton<IDiscoveryProvider>(new MockDiscoveryProvider());
            });
        });
        _client = _factory.CreateClient();
    }

    [Fact]
    public async Task GetNetworkInterfaces_ReturnsOk()
    {
        var response = await _client.GetAsync("/api/devices/discovery/interfaces");
        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task StartScan_ReturnsOk()
    {
        var response = await _client.PostAsJsonAsync("/api/devices/discovery/scan", new { InterfaceIds = new List<string> { "eth0" } });
        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task GetScanStatus_ReturnsOk()
    {
        await _client.PostAsJsonAsync("/api/devices/discovery/scan", new { InterfaceIds = new List<string> { "eth0" } });
        var response = await _client.GetAsync("/api/devices/discovery/status");
        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task GetScanResults_ReturnsOk()
    {
        await _client.PostAsJsonAsync("/api/devices/discovery/scan", new { InterfaceIds = new List<string> { "eth0" } });
        var response = await _client.GetAsync("/api/devices/discovery/results");
        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task CancelScan_ReturnsOk()
    {
        await _client.PostAsJsonAsync("/api/devices/discovery/scan", new { InterfaceIds = new List<string> { "eth0" } });
        var response = await _client.PostAsync("/api/devices/discovery/cancel", null);
        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
    }

    private sealed class MockNetworkInterfaceMonitor : INetworkInterfaceMonitor
    {
        public IReadOnlyList<NetworkInterfaceInfo> GetActiveInterfaces() =>
            new[]
            {
                new NetworkInterfaceInfo("eth0", "Ethernet", OperationalStatus.Up,
                    IPAddress.Parse("192.168.1.100"), 24, true, false)
            };

        public IObservable<NetChange> Changes => new Subject<NetChange>();
        public void Dispose() { }
    }

    private sealed class MockDiscoveryProvider : IDiscoveryProvider
    {
        public Task<IEnumerable<NetworkCandidate>> DiscoverAsync(
            NetworkInterfaceInfo interfaceInfo, CancellationToken cancellationToken)
        {
            return Task.FromResult<IEnumerable<NetworkCandidate>>(new[]
            {
                new NetworkCandidate(IPAddress.Parse("192.168.1.5"), 80, "tcp",
                    interfaceInfo, CandidateType.UnverifiedNetworkDevice)
            });
        }
    }
}
