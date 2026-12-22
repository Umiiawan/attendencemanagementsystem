using System;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Tasks;
using AttendanceSystem.Application.Common.Network;
using AttendanceSystem.Infrastructure.Persistence;
using AttendanceSystem.IntegrationTests.Api;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using NetChange = AttendanceSystem.Application.Common.Network.NetworkChange;

namespace AttendanceSystem.IntegrationTests.DeviceDiscovery;

public sealed class AutomaticDiscoveryTests(PostgreSqlFixture postgres) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    private CustomWebApplicationFactory _factory = null!;
    private HttpClient _client = null!;

    public async Task InitializeAsync()
    {
        Environment.SetEnvironmentVariable("ConnectionStrings__Default", postgres.ConnectionString);
        Environment.SetEnvironmentVariable("Jwt__Issuer", "AttendanceSystem.Tests");
        Environment.SetEnvironmentVariable("Jwt__Audience", "AttendanceSystem.Tests");
        Environment.SetEnvironmentVariable("Jwt__Key", $"test-jwt-{Guid.NewGuid():N}-{Guid.NewGuid():N}");

        await using (var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(postgres.ConnectionString).Options))
        {
            await db.Database.EnsureDeletedAsync();
            await db.Database.MigrateAsync();
            db.DiscoverySettings.Add(new AppDiscoverySetting
            {
                Id = 1, AutoDiscoveryEnabled = true, ScanOnStartup = true, ScanOnNetworkChanges = true,
                PeriodicDiscoveryEnabled = false, PeriodicIntervalSeconds = 10,
                AuthorizedInterfaceIds = "[\"eth0\"]", UpdatedAt = DateTimeOffset.UtcNow, LastScanState = "Idle"
            });
            await db.SaveChangesAsync();
        }
        _factory = new CustomWebApplicationFactory();
        _client = _factory.CreateClient();
    }

    public Task DisposeAsync()
    {
        _client?.Dispose();
        _factory?.Dispose();
        return Task.CompletedTask;
    }

    [Fact]
    public async Task StartupAndNetworkChangeDiscovery_RunAndPersistStatus_DisabledStopsScans()
    {
        var first = await WaitForCompletionAsync(DateTimeOffset.MinValue, TimeSpan.FromSeconds(15));
        Assert.True(first > DateTimeOffset.MinValue);
        var firstCount = await ReadResultCountAsync();
        Assert.True(firstCount >= 1);
        var approvalFound = false;
        for (var attempt = 0; attempt < 20 && !approvalFound; attempt++)
        {
            using var scope = _factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            approvalFound = await db.DeviceNotifications.AnyAsync(x => x.Category == "discovered_device_approval");
            if (!approvalFound) await Task.Delay(250);
        }
        Assert.True(approvalFound, "A discovered supported candidate should create an approval notification.");
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal(0, await db.Devices.CountAsync());
        }

        MockNetworkInterfaceMonitor.ChangeSubject.OnNext(new NetChange(NetworkChangeKind.AddressChanged, "eth0"));
        var second = await WaitForCompletionAsync(first, TimeSpan.FromSeconds(15));
        Assert.True(second > first);

        var periodic = await _client.PutAsJsonAsync("/api/v1/devices/discovery/settings", new
        {
            AutoDiscoveryEnabled = true, ScanOnStartup = false, ScanOnNetworkChanges = false,
            PeriodicDiscoveryEnabled = true, PeriodicIntervalSeconds = 10, AuthorizedInterfaceIds = new[] { "eth0" }
        });
        Assert.True(periodic.IsSuccessStatusCode);
        var third = await WaitForCompletionAsync(second, TimeSpan.FromSeconds(15));
        Assert.True(third > second);

        var disabled = await _client.PutAsJsonAsync("/api/v1/devices/discovery/settings", new
        {
            AutoDiscoveryEnabled = false, ScanOnStartup = false, ScanOnNetworkChanges = false,
            PeriodicDiscoveryEnabled = false, PeriodicIntervalSeconds = 10, AuthorizedInterfaceIds = new[] { "eth0" }
        });
        Assert.True(disabled.IsSuccessStatusCode);
        await WaitForIdleAsync(TimeSpan.FromSeconds(15));
        var baseline = await ReadCompletedAsync();
        await Task.Delay(TimeSpan.FromSeconds(4));
        Assert.Equal(baseline, await ReadCompletedAsync());
    }

    private async Task WaitForIdleAsync(TimeSpan timeout)
    {
        var deadline = DateTimeOffset.UtcNow + timeout;
        while (DateTimeOffset.UtcNow < deadline)
        {
            using var scope = _factory.Services.CreateScope();
            var coordinator = scope.ServiceProvider.GetRequiredService<AttendanceSystem.Application.DeviceDiscovery.IDiscoveryCoordinator>();
            if (coordinator.GetScanStatus().State != AttendanceSystem.Application.DeviceDiscovery.ScanState.Scanning) return;
            await Task.Delay(250);
        }
        throw new TimeoutException("Discovery scan did not become idle before the timeout.");
    }

    private async Task<DateTimeOffset?> ReadCompletedAsync()
    {
        using var scope = _factory.Services.CreateScope();
        var settings = scope.ServiceProvider.GetRequiredService<AttendanceSystem.Application.DeviceDiscovery.IDiscoverySettingsService>();
        return (await settings.GetAsync()).LastCompletedScanAt;
    }

    private async Task<DateTimeOffset> WaitForCompletionAsync(DateTimeOffset after, TimeSpan timeout, bool throwOnTimeout = true)
    {
        var deadline = DateTimeOffset.UtcNow + timeout;
        while (DateTimeOffset.UtcNow < deadline)
        {
            using var scope = _factory.Services.CreateScope();
            var settings = scope.ServiceProvider.GetRequiredService<AttendanceSystem.Application.DeviceDiscovery.IDiscoverySettingsService>();
            var current = await settings.GetAsync();
            if (current.LastCompletedScanAt is { } completed && completed > after) return completed;
            await Task.Delay(300);
        }
        if (throwOnTimeout) throw new TimeoutException("Automatic discovery did not complete before the timeout.");
        return after;
    }

    private async Task<int> ReadResultCountAsync()
    {
        using var scope = _factory.Services.CreateScope();
        var settings = scope.ServiceProvider.GetRequiredService<AttendanceSystem.Application.DeviceDiscovery.IDiscoverySettingsService>();
        return (await settings.GetAsync()).LastScanResultCount;
    }
}
