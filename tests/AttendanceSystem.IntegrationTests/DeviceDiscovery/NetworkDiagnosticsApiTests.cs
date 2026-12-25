using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AttendanceSystem.IntegrationTests.Api;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AttendanceSystem.IntegrationTests.DeviceDiscovery;

/// <summary>
/// Regression tests for <c>NetworkDiagnosticsController</c>. The shared
/// <see cref="CustomWebApplicationFactory"/> replaces <c>INetworkInterfaceMonitor</c> with a
/// mock exposing "eth0" at 192.168.1.100/24 (Ethernet), so the diagnose endpoint is deterministic.
/// These guard the H09.1 fix: DeviceAddress is a JSON string parsed with IPAddress.TryParse
/// (previously <c>IPAddress?</c>, so every request failed with 400), and the recommended
/// address is serialized as a string.
/// </summary>
public sealed class NetworkDiagnosticsApiTests : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    private readonly PostgreSqlFixture _postgres;
    private CustomWebApplicationFactory _factory = null!;
    private HttpClient _client = null!;

    public NetworkDiagnosticsApiTests(PostgreSqlFixture postgres) => _postgres = postgres;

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
        await db.Database.MigrateAsync();
    }

    public Task DisposeAsync()
    {
        _client?.Dispose();
        _factory?.Dispose();
        return Task.CompletedTask;
    }

    [Fact]
    public async Task Diagnose_InvalidDeviceAddress_ReturnsBadRequest()
    {
        var response = await _client.PostAsJsonAsync("/api/v1/devices/network/diagnose",
            new { InterfaceId = "eth0", ConnectionType = "auto", DeviceAddress = "not-an-ip" });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Diagnose_ValidDeviceAddress_ParsesAndReachesInterfaceLookup()
    {
        // A valid IP must pass the parse gate and fail only because the interface is unknown (404),
        // never with the 400 that the string→IPAddress binding bug used to produce.
        var response = await _client.PostAsJsonAsync("/api/v1/devices/network/diagnose",
            new { InterfaceId = "definitely-missing-interface", ConnectionType = "auto", DeviceAddress = "192.168.1.50" });
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Diagnose_MissingDeviceAddress_ReturnsOk()
    {
        var response = await _client.PostAsJsonAsync("/api/v1/devices/network/diagnose",
            new { InterfaceId = "eth0", ConnectionType = "auto", DeviceAddress = (string?)null });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Diagnose_RequiresAuthentication()
    {
        // A plain factory uses the real JWT authentication (no TestAuthenticationHandler),
        // so an unauthenticated request must be rejected before any network work occurs.
        using var anonymous = new WebApplicationFactory<Program>().WithWebHostBuilder(builder => builder.UseEnvironment("Testing"));
        using var client = anonymous.CreateClient();
        var response = await client.PostAsJsonAsync("/api/v1/devices/network/diagnose",
            new { InterfaceId = "eth0", ConnectionType = "auto", DeviceAddress = "192.168.1.50" });
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Diagnose_RecommendedAddressSerializesAsString()
    {
        // 10.50.50.5 is on a different subnet than the mock 192.168.1.100/24 interface,
        // so a recommendation is produced and its address must be a JSON string.
        var response = await _client.PostAsJsonAsync("/api/v1/devices/network/diagnose",
            new { InterfaceId = "eth0", ConnectionType = "direct-ethernet", DeviceAddress = "10.50.50.5", DevicePrefixLength = 24 });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("DifferentSubnet", json.RootElement.GetProperty("status").GetString());
        var recommendation = json.RootElement.GetProperty("recommendation");
        Assert.Equal(JsonValueKind.String, recommendation.GetProperty("address").ValueKind);
        Assert.False(string.IsNullOrWhiteSpace(recommendation.GetProperty("address").GetString()));
    }

    [Fact]
    public async Task Diagnose_AutoNeverSuggestsAddingAnAddress()
    {
        var response = await _client.PostAsJsonAsync("/api/v1/devices/network/diagnose",
            new { InterfaceId = "eth0", ConnectionType = "auto", DeviceAddress = "10.50.50.5" });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("DifferentSubnet", json.RootElement.GetProperty("status").GetString());
        Assert.True(!json.RootElement.TryGetProperty("recommendation", out var recommendation) || recommendation.ValueKind == JsonValueKind.Null);
    }

    [Fact]
    public async Task Identify_RequiresAuthentication()
    {
        using var anonymous = new WebApplicationFactory<Program>().WithWebHostBuilder(builder => builder.UseEnvironment("Testing"));
        using var client = anonymous.CreateClient();
        var response = await client.PostAsJsonAsync("/api/v1/devices/discovery/identify",
            new { Address = "192.168.1.5", InterfaceId = "eth0", ObservedOpenPorts = new[] { 80 } });
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Identify_PublicAddress_IsRejected()
    {
        var response = await _client.PostAsJsonAsync("/api/v1/devices/discovery/identify",
            new { Address = "8.8.8.8", InterfaceId = "eth0", ObservedOpenPorts = new[] { 80 } });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Identify_AddressOutsideInterfaceSubnet_IsRejected()
    {
        var response = await _client.PostAsJsonAsync("/api/v1/devices/discovery/identify",
            new { Address = "10.0.0.5", InterfaceId = "eth0", ObservedOpenPorts = new[] { 80 } });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Identify_UnknownInterface_ReturnsNotFound()
    {
        var response = await _client.PostAsJsonAsync("/api/v1/devices/discovery/identify",
            new { Address = "192.168.1.5", InterfaceId = "missing", ObservedOpenPorts = new[] { 80 } });
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Identify_NoObservedPorts_IsRejected()
    {
        var response = await _client.PostAsJsonAsync("/api/v1/devices/discovery/identify",
            new { Address = "192.168.1.5", InterfaceId = "eth0", ObservedOpenPorts = Array.Empty<int>() });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Authenticate_RequiresAuthentication()
    {
        using var anonymous = new WebApplicationFactory<Program>().WithWebHostBuilder(builder => builder.UseEnvironment("Testing"));
        using var client = anonymous.CreateClient();
        var response = await client.PostAsJsonAsync("/api/v1/devices/discovery/authenticate",
            new { Address = "192.168.1.5", InterfaceId = "eth0", Protocol = "zkteco", CommunicationKey = "123456" });
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Authenticate_PublicAddress_IsRejected()
    {
        var response = await _client.PostAsJsonAsync("/api/v1/devices/discovery/authenticate",
            new { Address = "8.8.8.8", InterfaceId = "eth0", Protocol = "zkteco", CommunicationKey = "123456" });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Authenticate_AddressOutsideInterfaceSubnet_IsRejected()
    {
        var response = await _client.PostAsJsonAsync("/api/v1/devices/discovery/authenticate",
            new { Address = "10.0.0.5", InterfaceId = "eth0", Protocol = "zkteco", CommunicationKey = "123456" });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Authenticate_UnknownProtocol_IsRejected()
    {
        var response = await _client.PostAsJsonAsync("/api/v1/devices/discovery/authenticate",
            new { Address = "192.168.1.5", InterfaceId = "eth0", Protocol = "made-up", CommunicationKey = "123456" });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

}
