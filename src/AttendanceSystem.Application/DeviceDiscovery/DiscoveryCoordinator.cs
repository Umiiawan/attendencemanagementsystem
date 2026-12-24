using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using AttendanceSystem.Application.Common.Network;
using AttendanceSystem.Application.Common.Network.Discovery;
using Microsoft.Extensions.Logging;

namespace AttendanceSystem.Application.DeviceDiscovery;

public class DiscoveryCoordinator : IDiscoveryCoordinator, IDisposable
{
    private readonly ILogger<DiscoveryCoordinator> _logger;
    private readonly INetworkInterfaceMonitor _interfaceMonitor;
    private readonly IEnumerable<IDiscoveryProvider> _providers;
    private readonly SemaphoreSlim _scanLock = new(1, 1);
    private CancellationTokenSource? _scanCts;
    private Task? _scanTask;
    private readonly ConcurrentBag<NetworkCandidate> _results = new();
    private DiscoveryScanStatus _status = new(ScanState.Idle, 0, null, null);

    public DiscoveryCoordinator(
        ILogger<DiscoveryCoordinator> logger,
        INetworkInterfaceMonitor interfaceMonitor,
        IEnumerable<IDiscoveryProvider> providers)
    {
        _logger = logger;
        _interfaceMonitor = interfaceMonitor;
        _providers = providers;
    }

    public async Task<DiscoveryScanResult> StartScanAsync(
        IEnumerable<NetworkInterfaceInfo> interfaces,
        CancellationToken cancellationToken,
        IReadOnlyCollection<IPAddress>? knownAddresses = null)
    {
        await _scanLock.WaitAsync(cancellationToken);
        try
        {
            if (_scanTask != null && !_scanTask.IsCompleted)
                return new DiscoveryScanResult(false, "Scan already in progress");

            _scanCts?.Cancel();
            _scanCts = new CancellationTokenSource();
            _results.Clear();
            _status = new DiscoveryScanStatus(ScanState.Scanning, 0, DateTime.UtcNow, null);

            _scanTask = Task.Run(async () => await ExecuteScanAsync(interfaces, knownAddresses, _scanCts.Token), cancellationToken);
            return new DiscoveryScanResult(true, "Scan started");
        }
        finally
        {
            _scanLock.Release();
        }
    }

    private async Task ExecuteScanAsync(
        IEnumerable<NetworkInterfaceInfo> interfaces,
        IReadOnlyCollection<IPAddress>? knownAddresses,
        CancellationToken cancellationToken)
    {
        try
        {
            var progress = 0;
            var interfaceList = interfaces.ToList();
            var providers = _providers.ToList();
            if (providers.Count == 1 && providers[0] is BoundedNetworkDiscovery bounded)
            {
                var batch = await bounded.DiscoverAsync(interfaceList, knownAddresses, cancellationToken);
                foreach (var candidate in batch)
                {
                    _results.Add(candidate);
                    progress++;
                    UpdateStatus(ScanState.Scanning, progress);
                }
                UpdateStatus(ScanState.Completed, 100, completedAt: DateTime.UtcNow);
                return;
            }
            var totalInterfaces = interfaceList.Count;
            foreach (var @interface in interfaceList)
            {
                if (cancellationToken.IsCancellationRequested)
                    break;

                foreach (var provider in providers)
                {
                    var providerResults = await provider.DiscoverAsync(@interface, cancellationToken);
                    foreach (var candidate in providerResults)
                    {
                        _results.Add(candidate);
                        progress++;
                        UpdateStatus(ScanState.Scanning, progress);
                    }
                }
                progress++; // Interface-level progress
                UpdateStatus(ScanState.Scanning, (int)((progress / (float)Math.Max(1, totalInterfaces)) * 100));
            }

            UpdateStatus(ScanState.Completed, 100, completedAt: DateTime.UtcNow);
        }
        catch (OperationCanceledException)
        {
            UpdateStatus(ScanState.Cancelled, 0, completedAt: DateTime.UtcNow);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Discovery scan failed");
            UpdateStatus(ScanState.Failed, 0, completedAt: DateTime.UtcNow);
        }
    }

    private void UpdateStatus(ScanState state, int progress, DateTime? completedAt = null)
    {
        var startedAt = _status.StartedAt ?? DateTime.UtcNow;
        _status = new DiscoveryScanStatus(state, progress, startedAt, completedAt);
    }

    public Task CancelScanAsync()
    {
        _scanCts?.Cancel();
        return Task.CompletedTask;
    }

    public DiscoveryScanStatus GetScanStatus() => _status;

    public IEnumerable<NetworkCandidate> GetScanResults() => _results.OrderBy(c => c.Address.ToString(), StringComparer.Ordinal);

    public void Dispose()
    {
        _scanCts?.Dispose();
        _scanLock.Dispose();
        GC.SuppressFinalize(this);
    }
}
