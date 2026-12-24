using System.Net;
using System.Net.Sockets;
using AttendanceSystem.Application.Common.Network;
using AttendanceSystem.Application.Common.Network.Discovery;
using AttendanceSystem.Application.DeviceDiscovery;
using AttendanceSystem.Application.DTOs.Notifications;
using AttendanceSystem.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AttendanceSystem.Infrastructure.Network;

/// <summary>Single-host automatic discovery loop. Manual scans use the same coordinator and are never overlapped.</summary>
public sealed class BackgroundDiscoveryService(
    IDiscoverySettingsService settings,
    IDiscoveryCoordinator coordinator,
    INetworkInterfaceMonitor interfaces,
    IDeviceNotificationService notifications,
    AppDbContext db,
    ILogger<BackgroundDiscoveryService> logger) : BackgroundService
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan NetworkChangeDebounce = TimeSpan.FromSeconds(3);
    private long _networkChangeVersion;
    private string? _lastRecordedState;
    private DateTime? _lastRecordedCompletedAt;
    private long _recordedNetworkVersion;
    private DateTimeOffset _lastPeriodicScan = DateTimeOffset.MinValue;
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
        var current = await settings.GetAsync(cancellationToken);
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
            var latest = await settings.GetAsync(cancellationToken);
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

    private async Task RecordCoordinatorStateAsync(CancellationToken cancellationToken)
    {
        var status = coordinator.GetScanStatus();
        if (status.State.ToString() == _lastRecordedState && status.CompletedAt == _lastRecordedCompletedAt) return;
        var results = coordinator.GetScanResults().ToArray();
        await settings.RecordScanStateAsync(status.State.ToString(), status.CompletedAt, results.Length, cancellationToken);
        if (status.State == ScanState.Completed)
            await NotifyDiscoveredSupportAsync(results, cancellationToken);
        _lastRecordedState = status.State.ToString();
        _lastRecordedCompletedAt = status.CompletedAt;
    }

    private async Task NotifyDiscoveredSupportAsync(IReadOnlyList<NetworkCandidate> results, CancellationToken cancellationToken)
    {
        var supported = results.Where(x => x.Type == CandidateType.UnverifiedBiometricCandidate && x.Protocol is not null).ToArray();
        if (supported.Length == 0) return;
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
        return interfaces.GetActiveInterfaces().Where(x => ids.Contains(x.Id)).ToList();
    }

    private async Task TryTriggerAsync(DiscoverySettingsDto current, string trigger, CancellationToken cancellationToken)
    {
        if (!current.AutoDiscoveryEnabled) return;
        var targets = AuthorizedInterfaces(current);
        if (targets.Count == 0) return;
        if (coordinator.GetScanStatus().State == ScanState.Scanning) return;
        var knownAddresses = await GetKnownAddressesAsync(cancellationToken);
        var result = await coordinator.StartScanAsync(targets, cancellationToken, knownAddresses);
        if (result.Success)
        {
            logger.LogInformation("Automatic discovery scan started by {Trigger} for {Count} authorized interface(s)", trigger, targets.Count);
            await settings.RecordScanStateAsync("Scanning", null, 0, cancellationToken);
        }
    }

    private async Task<IReadOnlyCollection<IPAddress>> GetKnownAddressesAsync(CancellationToken cancellationToken)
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
