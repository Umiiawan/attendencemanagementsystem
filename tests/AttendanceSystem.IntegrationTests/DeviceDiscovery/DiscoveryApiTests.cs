using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Net.NetworkInformation;
using System.Text.Json;
using System.Reactive;
using System.Reactive.Subjects;
using System.Threading;
using System.Threading.Tasks;
using AttendanceSystem.Application.Common.Network;
using AttendanceSystem.Application.Common.Network.Discovery;
using AttendanceSystem.Application.DeviceDiscovery;
using AttendanceSystem.Application.Licensing;
using AttendanceSystem.IntegrationTests.Api;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;
using NetChange = AttendanceSystem.Application.Common.Network.NetworkChange;

namespace AttendanceSystem.IntegrationTests.DeviceDiscovery;

public sealed class DiscoveryApiTests : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    private readonly PostgreSqlFixture _postgres;
    private CustomWebApplicationFactory _factory = null!;
    private HttpClient _client = null!;

    public DiscoveryApiTests(PostgreSqlFixture postgres) => _postgres = postgres;

    public async Task InitializeAsync()
    {
        Environment.SetEnvironmentVariable("ConnectionStrings__Default", _postgres.ConnectionString);
        Environment.SetEnvironmentVariable("Jwt__Issuer", "AttendanceSystem.Tests");
        Environment.SetEnvironmentVariable("Jwt__Audience", "AttendanceSystem.Tests");
        Environment.SetEnvironmentVariable("Jwt__Key", $"test-jwt-{Guid.NewGuid():N}-{Guid.NewGuid():N}");

        _factory = new CustomWebApplicationFactory();
        _client = _factory.CreateClient();

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AttendanceSystem.Infrastructure.Persistence.AppDbContext>();
        await db.Database.EnsureDeletedAsync();
        await db.Database.MigrateAsync();
    }

    public Task DisposeAsync()
    {
        _client?.Dispose();
        _factory?.Dispose();
        return Task.CompletedTask;
    }

    [Fact]
    public async Task GetNetworkInterfaces_ReturnsOk()
    {
        var response = await _client.GetAsync("/api/v1/devices/discovery/interfaces");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task StartScan_ReturnsOk()
    {
        var settings = await _client.PutAsJsonAsync("/api/v1/devices/discovery/settings", new SaveDiscoverySettingsRequest
        {
            AuthorizedInterfaceIds = new[] { "eth0" }
        });
        Assert.Equal(HttpStatusCode.OK, settings.StatusCode);
        var response = await _client.PostAsJsonAsync("/api/v1/devices/discovery/scan", new { InterfaceIds = new List<string> { "eth0" } });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task StartScan_RejectsInterfaceWithoutAuthorization()
    {
        var response = await _client.PostAsJsonAsync("/api/v1/devices/discovery/scan", new { InterfaceIds = new List<string> { "eth0" } });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task GetScanStatus_ReturnsOk()
    {
        await _client.PostAsJsonAsync("/api/v1/devices/discovery/scan", new { InterfaceIds = new List<string> { "eth0" } });
        var response = await _client.GetAsync("/api/v1/devices/discovery/status");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task GetScanResults_ReturnsOk()
    {
        await _client.PostAsJsonAsync("/api/v1/devices/discovery/scan", new { InterfaceIds = new List<string> { "eth0" } });
        var response = await _client.GetAsync("/api/v1/devices/discovery/results");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task DiscoverySettings_PersistAndValidateInterval()
    {
        var update = new
        {
            AutoDiscoveryEnabled = false, ScanOnStartup = false, ScanOnNetworkChanges = false,
            PeriodicDiscoveryEnabled = false, PeriodicIntervalSeconds = 10, AuthorizedInterfaceIds = new[] { "eth0" }
        };
        var saved = await _client.PutAsJsonAsync("/api/v1/devices/discovery/settings", update);
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        using var savedDocument = JsonDocument.Parse(await saved.Content.ReadAsStringAsync());
        Assert.False(savedDocument.RootElement.GetProperty("autoDiscoveryEnabled").GetBoolean());
        Assert.Equal("eth0", savedDocument.RootElement.GetProperty("authorizedInterfaceIds")[0].GetString());

        using var scope = _factory.Services.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<AttendanceSystem.Application.DeviceDiscovery.IDiscoverySettingsService>();
        var persisted = await service.GetAsync();
        Assert.False(persisted.AutoDiscoveryEnabled);
        Assert.Contains("eth0", persisted.AuthorizedInterfaceIds);

        var invalid = await _client.PutAsJsonAsync("/api/v1/devices/discovery/settings", new
        {
            AutoDiscoveryEnabled = false, ScanOnStartup = false, ScanOnNetworkChanges = false,
            PeriodicDiscoveryEnabled = false, PeriodicIntervalSeconds = 5, AuthorizedInterfaceIds = new[] { "eth0" }
        });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
    }

    [Fact]
    public async Task CancelScan_ReturnsOk()
    {
        await _client.PostAsJsonAsync("/api/v1/devices/discovery/scan", new { InterfaceIds = new List<string> { "eth0" } });
        var response = await _client.PostAsync("/api/v1/devices/discovery/cancel", null);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}

public class CustomWebApplicationFactory : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureTestServices(services =>
        {
            services.AddAuthentication(options =>
            {
                options.DefaultAuthenticateScheme = "Test";
                options.DefaultChallengeScheme = "Test";
                options.DefaultForbidScheme = "Test";
            }).AddScheme<AuthenticationSchemeOptions, TestAuthenticationHandler>("Test", _ => { });
            services.RemoveAll<ILicenseService>();
            services.AddSingleton<ILicenseService, ActiveTestLicenseService>();
            services.RemoveAll<INetworkInterfaceMonitor>();
            services.RemoveAll<IDiscoveryProvider>();
            services.RemoveAll<IDiscoveryCoordinator>();
            services.AddSingleton<INetworkInterfaceMonitor>(new MockNetworkInterfaceMonitor());
            services.AddSingleton<IDiscoveryProvider>(new MockDiscoveryProvider());
            services.AddSingleton<IDiscoveryCoordinator, DiscoveryCoordinator>();
        });
    }
}

internal sealed class MockNetworkInterfaceMonitor : INetworkInterfaceMonitor
{
    public static readonly Subject<NetChange> ChangeSubject = new();
    public IReadOnlyList<NetworkInterfaceInfo> GetActiveInterfaces()
    {
        return new[]
        {
            new NetworkInterfaceInfo("eth0", "Ethernet", System.Net.NetworkInformation.OperationalStatus.Up,
                IPAddress.Parse("192.168.1.100"), 24, true, false)
        };
    }

    public IObservable<NetChange> Changes => ChangeSubject;
    public void Dispose() { }
}

internal sealed class MockDiscoveryProvider : IDiscoveryProvider
{
    public Task<IEnumerable<NetworkCandidate>> DiscoverAsync(
        NetworkInterfaceInfo interfaceInfo, CancellationToken cancellationToken)
    {
        return Task.FromResult<IEnumerable<NetworkCandidate>>(new[]
        {
            new NetworkCandidate(IPAddress.Parse("192.168.1.5"), 80, "tcp",
                interfaceInfo, CandidateType.UnverifiedNetworkDevice),
            new NetworkCandidate(IPAddress.Parse("192.168.1.6"), 80, "hikvision",
                interfaceInfo, CandidateType.UnverifiedBiometricCandidate, "hikvision")
        });
    }
}
