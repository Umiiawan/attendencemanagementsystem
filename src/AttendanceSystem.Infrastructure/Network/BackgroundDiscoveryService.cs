using System.Net;
using System.Net.Sockets;
using AttendanceSystem.Application.Common.Network;
using AttendanceSystem.Application.Common.Network.Discovery;
using AttendanceSystem.Application.DeviceDiscovery;
using AttendanceSystem.Application.DTOs.Notifications;
using AttendanceSystem.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AttendanceSystem.Infrastructure.Network;

/// <summary>Single-host automatic discovery loop. Manual scans use the same coordinator and are never overlapped.</summary>
public sealed class BackgroundDiscoveryService(
    IServiceScopeFactory scopes,
    IDiscoveryCoordinator coordinator,
    INetworkInterfaceMonitor interfaces,
    ILogger<BackgroundDiscoveryService> logger) : BackgroundService
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan SettingsRefreshInterval = TimeSpan.FromSeconds(10);
    private DiscoverySettingsDto? _cachedSettings;
    private DateTimeOffset _settingsReadAt;
    private static readonly TimeSpan NetworkChangeDebounce = TimeSpan.FromSeconds(3);
    private long _networkChangeVersion;
    private string? _lastRecordedState;
    private DateTime? _lastRecordedCompletedAt;
    private long _recordedNetworkVersion;
    private DateTimeOffset _lastPeriodicScan = DateTimeOffset.UtcNow;
    private bool _startupChecked;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var changes = interfaces.Changes.Subscribe(_ => Interlocked.Increment(ref _networkChangeVersion));
        try { await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken); }
        catch (OperationCanceledException) { return; }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await TickAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception exception) { logger.LogError(exception, "Automatic discovery cycle failed"); }
            try { await Task.Delay(PollInterval, stoppingToken); }
            catch (OperationCanceledException) { break; }
        }
    }

    private async Task TickAsync(CancellationToken cancellationToken)
    {
        await RecordCoordinatorStateAsync(cancellationToken);
        if (_cachedSettings is null || DateTimeOffset.UtcNow - _settingsReadAt >= SettingsRefreshInterval)
        {
            _cachedSettings = await ReadSettingsAsync(cancellationToken);
            _settingsReadAt = DateTimeOffset.UtcNow;
        }
        var current = _cachedSettings;
        if (!_startupChecked)
        {
            _startupChecked = true;
            if (current.AutoDiscoveryEnabled && current.ScanOnStartup)
                await TryTriggerAsync(current, "startup", cancellationToken);
        }
        if (!current.AutoDiscoveryEnabled) return;
        var authorized = AuthorizedInterfaces(current);
        if (authorized.Count == 0) return;
        if (coordinator.GetScanStatus().State == ScanState.Scanning) return;

        var networkVersion = Interlocked.Read(ref _networkChangeVersion);
        if (current.ScanOnNetworkChanges && networkVersion > _recordedNetworkVersion)
        {
            try { await Task.Delay(NetworkChangeDebounce, cancellationToken); }
            catch (OperationCanceledException) { return; }
            _recordedNetworkVersion = Interlocked.Read(ref _networkChangeVersion);
            var latest = await ReadSettingsAsync(cancellationToken);
            if (latest.AutoDiscoveryEnabled && latest.ScanOnNetworkChanges)
                await TryTriggerAsync(latest, "network-change", cancellationToken);
            return;
        }

        if (current.PeriodicDiscoveryEnabled &&
            DateTimeOffset.UtcNow - _lastPeriodicScan >= TimeSpan.FromSeconds(current.PeriodicIntervalSeconds))
        {
            await TryTriggerAsync(current, "periodic", cancellationToken);
            _lastPeriodicScan = DateTimeOffset.UtcNow;
        }
    }

    // A fresh scope for each read avoids retaining tracked settings across the debounce or polls.
    private async Task<DiscoverySettingsDto> ReadSettingsAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IDiscoverySettingsService>().GetAsync(cancellationToken);
    }

    private async Task RecordCoordinatorStateAsync(CancellationToken cancellationToken)
    {
        var status = coordinator.GetScanStatus();
        if (status.State.ToString() == _lastRecordedState && status.CompletedAt == _lastRecordedCompletedAt) return;
        var results = coordinator.GetScanResults().ToArray();
        await using var scope = scopes.CreateAsyncScope();
        var settings = scope.ServiceProvider.GetRequiredService<IDiscoverySettingsService>();
        await settings.RecordScanStateAsync(status.State.ToString(), status.CompletedAt, results.Length, cancellationToken);
        if (status.State == ScanState.Completed)
            await NotifyDiscoveredSupportAsync(results, scope.ServiceProvider, cancellationToken);
        _lastRecordedState = status.State.ToString();
        _lastRecordedCompletedAt = status.CompletedAt;
        // A manual scan also satisfies the periodic discovery interval; don't immediately replace its evidence.
        if (status.CompletedAt.HasValue) _lastPeriodicScan = DateTimeOffset.UtcNow;
    }

    private static async Task NotifyDiscoveredSupportAsync(IReadOnlyList<NetworkCandidate> results, IServiceProvider services, CancellationToken cancellationToken)
    {
        var supported = results.Where(x => x.Type == CandidateType.UnverifiedBiometricCandidate && x.Protocol is not null).ToArray();
        if (supported.Length == 0) return;
        var db = services.GetRequiredService<AppDbContext>();
        var notifications = services.GetRequiredService<IDeviceNotificationService>();
        var registered = await db.Devices.AsNoTracking().Select(x => new { x.IpAddress, x.Port }).ToListAsync(cancellationToken);
        foreach (var candidate in supported)
        {
            var address = candidate.Address.ToString();
            if (registered.Any(x => string.Equals(x.IpAddress, address, StringComparison.OrdinalIgnoreCase) && x.Port == (candidate.Port ?? 0))) continue;
            var dedup = $"{address}:{candidate.Port}:{candidate.Protocol}";
            await notifications.CreateAsync(new DeviceNotificationCreate(
                NotificationCategories.DiscoveredDeviceApproval, "warning",
                "New device requires approval",
                $"A supported device candidate was discovered at {address}:{candidate.Port} ({candidate.Protocol}). Review and verify it before registering it. No registration or credential exchange was performed automatically.",
                DeviceName: candidate.UnverifiedManufacturer ?? candidate.Protocol,
                DedupKey: dedup, DedupWindow: TimeSpan.FromHours(6)), cancellationToken);
        }
    }

    private List<NetworkInterfaceInfo> AuthorizedInterfaces(DiscoverySettingsDto current)
    {
        var ids = current.AuthorizedInterfaceIds.ToHashSet(StringComparer.Ordinal);
        return interfaces.GetActiveInterfaces().Where(x => ids.Contains(x.Id) && x.CanDiscover).ToList();
    }

    private async Task TryTriggerAsync(DiscoverySettingsDto current, string trigger, CancellationToken cancellationToken)
    {
        // Never use cached authorization when starting an automatic scan.
        current = await ReadSettingsAsync(cancellationToken);
        if (!current.AutoDiscoveryEnabled ||
            (trigger == "startup" && !current.ScanOnStartup) ||
            (trigger == "periodic" && !current.PeriodicDiscoveryEnabled) ||
            (trigger == "network-change" && !current.ScanOnNetworkChanges)) return;
        var targets = AuthorizedInterfaces(current);
        if (targets.Count == 0) return;
        if (coordinator.GetScanStatus().State == ScanState.Scanning) return;
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var knownAddresses = await GetKnownAddressesAsync(db, cancellationToken);
        var result = await coordinator.StartScanAsync(targets, cancellationToken, knownAddresses);
        if (result.Success)
        {
            _lastPeriodicScan = DateTimeOffset.UtcNow;
            logger.LogInformation("Automatic discovery scan started by {Trigger} for {Count} authorized interface(s)", trigger, targets.Count);
            await scope.ServiceProvider.GetRequiredService<IDiscoverySettingsService>()
                .RecordScanStateAsync("Scanning", null, 0, cancellationToken);
        }
    }

    private static async Task<IReadOnlyCollection<IPAddress>> GetKnownAddressesAsync(AppDbContext db, CancellationToken cancellationToken)
    {
        var hosts = await db.Devices.AsNoTracking().Select(x => x.IpAddress).ToListAsync(cancellationToken);
        var addresses = new List<IPAddress>();
        foreach (var host in hosts)
        {
            if (IPAddress.TryParse(host, out var address) && address.AddressFamily == AddressFamily.InterNetwork)
                addresses.Add(address);
        }
        return addresses;
    }
}
