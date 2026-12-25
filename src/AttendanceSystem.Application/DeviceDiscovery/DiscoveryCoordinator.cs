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
    private const int MaxConcurrentProviderCalls = 16;
    private static readonly TimeSpan OverallDeadline = TimeSpan.FromSeconds(65);
    private static readonly TimeSpan ProviderBudget = TimeSpan.FromSeconds(12);

    private readonly ILogger<DiscoveryCoordinator> _logger;
    private readonly INetworkInterfaceMonitor _interfaceMonitor;
    private readonly IEnumerable<IDiscoveryProvider> _providers;
    private readonly SemaphoreSlim _scanLock = new(1, 1);
    private CancellationTokenSource? _scanCts;
    private Task? _scanTask;
    private readonly ConcurrentDictionary<string, NetworkCandidate> _results = new(StringComparer.Ordinal);
    private readonly object _resultGate = new();
    private volatile DiscoveryScanStatus _status = new(ScanState.Idle, 0, null, null);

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

            var requestedIds = interfaces.Select(i => i.Id).ToHashSet(StringComparer.Ordinal);
            var live = _interfaceMonitor.GetActiveInterfaces().Where(i => requestedIds.Contains(i.Id) && i.CanDiscover).ToArray();
            if (live.Length == 0 || live.Length != requestedIds.Count)
                return new DiscoveryScanResult(false, "A selected interface has no active private IPv4 subnet.");
            cancellationToken.ThrowIfCancellationRequested();
            _scanCts?.Dispose();
            _scanCts = new CancellationTokenSource();
            var scanToken = _scanCts.Token;
            _results.Clear();
            _status = new DiscoveryScanStatus(ScanState.Scanning, 0, DateTime.UtcNow, null);

            _logger.LogInformation("Discovery scan started for {Count} authorized interface(s)", live.Length);
            // The accepted scan belongs to the coordinator, not to the HTTP request lifetime.
            _scanTask = Task.Run(() => ExecuteScanAsync(live, knownAddresses, scanToken));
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
            var completedProviders = 0;
            var completedProbes = 0;
            var totalProbes = 0;
            var progressGate = new object();
            var interfaceList = interfaces.ToList();
            var providers = _providers.ToList();
            var bounded = providers.OfType<BoundedNetworkDiscovery>().FirstOrDefault();
            var otherProviders = providers.Where(p => p is not BoundedNetworkDiscovery).ToList();
            var incomplete = false;
            var totalProviders = interfaceList.Count * otherProviders.Count;
            void PublishProgress()
            {
                var total = totalProbes + totalProviders;
                UpdateStatus(ScanState.Scanning, total == 0 ? 0 : Math.Min(99, (completedProbes + completedProviders) * 100 / total));
            }

            using var overallCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            overallCts.CancelAfter(OverallDeadline);
            var token = overallCts.Token;

            if (bounded is not null)
            {
                var batch = await bounded.DiscoverBatchAsync(interfaceList, knownAddresses, token,
                    (completed, total) => { completedProbes = completed; totalProbes = total; PublishProgress(); });
                foreach (var candidate in batch.Candidates) AddCandidate(candidate);
                incomplete |= !batch.Completed;
            }

            if (otherProviders.Count > 0 && !token.IsCancellationRequested)
            {
                using var providerCts = CancellationTokenSource.CreateLinkedTokenSource(token);
                providerCts.CancelAfter(ProviderBudget);
                var providerToken = providerCts.Token;
                using var semaphore = new SemaphoreSlim(MaxConcurrentProviderCalls, MaxConcurrentProviderCalls);
                var tasks = new List<Task>();

                foreach (var @interface in interfaceList)
                {
                    foreach (var provider in otherProviders)
                    {
                        tasks.Add(Task.Run(async () =>
                        {
                            try { await semaphore.WaitAsync(providerToken); }
                            catch (OperationCanceledException) { return; }
                            try
                            {
                                var found = await provider.DiscoverAsync(@interface, providerToken);
                                foreach (var candidate in found)
                                {
                                    AddCandidate(candidate);
                                }
                            }
                            catch (OperationCanceledException) { lock (progressGate) incomplete = true; }
                            catch (Exception exception)
                            {
                                lock (progressGate) incomplete = true;
                                _logger.LogWarning("Discovery provider {Provider} failed: {ErrorType}", provider.GetType().Name, exception.GetType().Name);
                            }
                            finally
                            {
                                lock (progressGate)
                                {
                                    if (!providerToken.IsCancellationRequested)
                                    {
                                        completedProviders++;
                                        PublishProgress();
                                    }
                                }
                                semaphore.Release();
                            }
                        }, providerToken));
                    }
                }

                try { await Task.WhenAll(tasks); }
                catch (OperationCanceledException) { incomplete = true; }
                incomplete |= providerToken.IsCancellationRequested;
            }

            if (cancellationToken.IsCancellationRequested)
            {
                UpdateStatus(ScanState.Cancelled, _status.Progress, completedAt: DateTime.UtcNow);
                return;
            }

            UpdateStatus(incomplete || overallCts.IsCancellationRequested ? ScanState.Incomplete : ScanState.Completed,
                incomplete || overallCts.IsCancellationRequested ? _status.Progress : 100, completedAt: DateTime.UtcNow);
        }
        catch (OperationCanceledException)
        {
            UpdateStatus(cancellationToken.IsCancellationRequested ? ScanState.Cancelled : ScanState.Incomplete, _status.Progress, completedAt: DateTime.UtcNow);
        }
        catch (Exception ex)
        {
            _logger.LogError("Discovery scan failed: {ErrorType}", ex.GetType().Name);
            UpdateStatus(ScanState.Failed, _status.Progress, completedAt: DateTime.UtcNow);
        }
        finally
        {
            _logger.LogInformation("Discovery scan ended: {State}, {Progress}% complete, {Count} candidates",
                _status.State, _status.Progress, _results.Count);
        }
    }

    private void AddCandidate(NetworkCandidate candidate)
    {
        if (candidate.Interface.SourceFor(candidate.Address) is null || candidate.Interface.IPv4Addresses.Contains(candidate.Address)) return;
        lock (_resultGate)
        {
            var key = $"{candidate.Address}|{candidate.Interface.Id}";
            if (_results.TryGetValue(key, out var existing))
                _results[key] = Merge(existing, candidate);
            else if (_results.Count < BoundedNetworkDiscovery.DefaultMaxCandidatesPerScan)
                _results[key] = candidate;
        }
    }

    private static NetworkCandidate Merge(NetworkCandidate existing, NetworkCandidate incoming) => existing with
    {
        ObservedOpenPorts = existing.ObservedOpenPorts.Union(incoming.ObservedOpenPorts).Distinct().OrderBy(p => p).ToList(),
        EvidenceSources = existing.EvidenceSources.Union(incoming.EvidenceSources).Distinct().ToList(),
        ProtocolHints = existing.ProtocolHints.Union(incoming.ProtocolHints).Distinct().ToList(),
        MacAddress = existing.MacAddress ?? incoming.MacAddress,
        HostName = existing.HostName ?? incoming.HostName,
        Reachability = existing.Reachability == CandidateReachability.Unknown ? incoming.Reachability : existing.Reachability,
        SuggestedAction = existing.SuggestedAction ?? incoming.SuggestedAction
    };

    private void UpdateStatus(ScanState state, int progress, DateTime? completedAt = null)
    {
        var startedAt = _status.StartedAt ?? DateTime.UtcNow;
        _status = new DiscoveryScanStatus(state, progress, startedAt, completedAt);
    }

    public async Task CancelScanAsync()
    {
        await _scanLock.WaitAsync();
        try { _scanCts?.Cancel(); }
        finally { _scanLock.Release(); }
    }

    public DiscoveryScanStatus GetScanStatus() => _status;

    public IEnumerable<NetworkCandidate> GetScanResults()
        => _results.Values.OrderBy(c => c.Address.ToString(), StringComparer.Ordinal).ToList();

    public void Dispose()
    {
        _scanCts?.Dispose();
        _scanLock.Dispose();
        GC.SuppressFinalize(this);
    }
}
