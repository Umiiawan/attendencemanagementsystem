using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using AttendanceSystem.Application.Common.Network;
using Microsoft.Extensions.Logging;

namespace AttendanceSystem.Application.Common.Network.Discovery;

/// <summary>
/// Bounded multi-interface active discovery. Replaces the old port-80-only probe with a
/// bounded multi-port registry and adds passive neighbor evidence, known-device prioritization
/// and deduplication. Ports are discovery hints only — an open port never proves protocol
/// compatibility (that is H09.3 fingerprinting).
/// </summary>
public class BoundedNetworkDiscovery : IDiscoveryProvider
{
    public const int DefaultMaxConcurrentProbes = 16;
    public const int DefaultMaxCandidatesPerScan = 256;
    public static readonly IReadOnlyList<int> DefaultPorts = new[] { 4370, 80, 443, 8000, 8080, 37777, 5011 };

    // Test-only hook to make scan cancellation deterministic in browser tests. Zero in production.
    private static readonly TimeSpan ProbeDelay = ReadProbeDelay();

    private static TimeSpan ReadProbeDelay()
    {
        // Test-only hook: honored ONLY when the host environment is "Testing", so it cannot slow
        // down production scanning.
        var environment = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT")
            ?? Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT");
        if (!string.Equals(environment, "Testing", StringComparison.OrdinalIgnoreCase)) return TimeSpan.Zero;

        var raw = Environment.GetEnvironmentVariable("ATTENDANCE_DISCOVERY_PROBE_DELAY_MS");
        return int.TryParse(raw, out var milliseconds) && milliseconds is > 0 and <= 5000
            ? TimeSpan.FromMilliseconds(milliseconds)
            : TimeSpan.Zero;
    }

    private static readonly IReadOnlyDictionary<int, string> PortHints = new Dictionary<int, string>
    {
        [4370] = "zkteco-tcp",
        [80] = "http",
        [443] = "https",
        [8000] = "http-alt",
        [8080] = "http-alt",
        [37777] = "dahua-tcp",
        [5011] = "anviz-local-api-hint"
    };

    private readonly ILogger<BoundedNetworkDiscovery> _logger;
    private readonly INeighborTableProvider _neighbors;
    private readonly int _maxConcurrentProbes;
    private readonly int _maxCandidatesPerScan;
    private readonly IReadOnlyList<int> _ports;
    private readonly TimeSpan _probeTimeout;
    private readonly TimeSpan _scanDeadline;

    public BoundedNetworkDiscovery(ILogger<BoundedNetworkDiscovery> logger, INeighborTableProvider neighbors)
        : this(logger, neighbors, DefaultPorts, DefaultMaxConcurrentProbes, DefaultMaxCandidatesPerScan,
              TimeSpan.FromMilliseconds(450), TimeSpan.FromSeconds(60))
    { }

    public BoundedNetworkDiscovery(
        ILogger<BoundedNetworkDiscovery> logger,
        INeighborTableProvider neighbors,
        IReadOnlyList<int> ports,
        int maxConcurrentProbes,
        int maxCandidatesPerScan,
        TimeSpan probeTimeout,
        TimeSpan scanDeadline)
    {
        _logger = logger;
        _neighbors = neighbors;
        _ports = ports.Distinct().Where(p => p is > 0 and < 65536).ToArray();
        _maxConcurrentProbes = maxConcurrentProbes;
        _maxCandidatesPerScan = maxCandidatesPerScan;
        _probeTimeout = probeTimeout;
        _scanDeadline = scanDeadline;
    }

    public int MaxConcurrentProbes => _maxConcurrentProbes;
    public int MaxTargetsPerScan => _maxCandidatesPerScan;
    public int MaxTotalProbes => _maxCandidatesPerScan * _ports.Count;

    /// <summary>Exposes the bounded authorized address scope for tests and diagnostics.</summary>
    public IReadOnlyList<IPAddress> GetAuthorizedTargets(IReadOnlyList<NetworkInterfaceInfo> interfaces)
        => CollectTargets(interfaces).Select(x => x.Address).ToList();

    public async Task<IEnumerable<NetworkCandidate>> DiscoverAsync(
        NetworkInterfaceInfo interfaceInfo,
        CancellationToken cancellationToken)
        => await DiscoverAsync(new[] { interfaceInfo }, null, cancellationToken);

    /// <summary>Layered discovery over several interfaces with a single global probe budget.</summary>
    public async Task<IEnumerable<NetworkCandidate>> DiscoverAsync(
        IEnumerable<NetworkInterfaceInfo> interfaces,
        IReadOnlyCollection<IPAddress>? knownAddresses,
        CancellationToken cancellationToken)
    {
        var batch = await DiscoverBatchAsync(interfaces, knownAddresses, cancellationToken);
        if (!batch.Completed)
            throw new OperationCanceledException("Discovery did not complete before cancellation or the scan deadline.", cancellationToken);
        return batch.Candidates;
    }

    /// <summary>
    /// Layered discovery that also reports whether every planned probe completed. Partial results are
    /// returned when the scan deadline or cancellation interrupts the scan, so callers can report an
    /// incomplete scan without discarding the candidates already found.
    /// </summary>
    public async Task<DiscoveryBatch> DiscoverBatchAsync(
        IEnumerable<NetworkInterfaceInfo> interfaces,
        IReadOnlyCollection<IPAddress>? knownAddresses,
        CancellationToken cancellationToken, Action<int, int>? reportProgress = null)
    {
        var interfaceList = interfaces.Where(i => i is not null).ToList();
        if (interfaceList.Count == 0) return new DiscoveryBatch(Array.Empty<NetworkCandidate>(), true);

        using var deadlineCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadlineCts.CancelAfter(_scanDeadline);
        var token = deadlineCts.Token;

        var targets = CollectTargets(interfaceList);
        var neighbors = await CollectNeighborsAsync(interfaceList, token);
        var plan = BuildProbePlan(targets, neighbors, knownAddresses ?? Array.Empty<IPAddress>(), interfaceList);

        _logger.LogInformation("Discovery planned {Targets} targets and {Probes} TCP probes", plan.Count, plan.Count * _ports.Count);
        var (openPorts, completed) = await ProbeAsync(plan, token, reportProgress);
        return new DiscoveryBatch(BuildCandidates(plan, openPorts).ToList(), completed);
    }

    // ------------------------------------------------------------------ target collection

    private List<(IPAddress Address, NetworkInterfaceInfo Interface)> CollectTargets(IReadOnlyList<NetworkInterfaceInfo> interfaces)
    {
        var targets = new List<(IPAddress Address, NetworkInterfaceInfo Interface)>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        // Interleave address ranges so a large first interface cannot consume the entire budget.
        // Prefer configured RFC1918 LANs over fallback link-local ranges, then interleave within each group.
        foreach (var linkLocal in new[] { false, true })
        {
            var ranges = interfaces.SelectMany(info => CalculatePermittedRanges(info, linkLocal)
                .Select(range => (Interface: info, Iterator: range.GetEnumerator()))).ToList();
            try
            {
                bool advanced;
                do
                {
                    advanced = false;
                    foreach (var (info, iterator) in ranges)
                    {
                        if (targets.Count >= _maxCandidatesPerScan) break;
                        if (!iterator.MoveNext()) continue;
                        advanced = true;
                        var address = iterator.Current;
                        if (!SubnetCalculator.IsPrivateOrLinkLocal(address) || IPAddress.IsLoopback(address) ||
                            interfaces.Any(i => i.IPv4Addresses.Contains(address))) continue;
                        if (seen.Add(CandidateKey(address, info))) targets.Add((address, info));
                    }
                } while (advanced && targets.Count < _maxCandidatesPerScan);
            }
            finally { foreach (var range in ranges) range.Iterator.Dispose(); }
        }
        return targets;
    }

    private List<IEnumerable<IPAddress>> CalculatePermittedRanges(NetworkInterfaceInfo interfaceInfo, bool linkLocal)
    {
        var ranges = new List<IEnumerable<IPAddress>>();
        foreach (var (address, prefix) in interfaceInfo.LocalSubnets)
        {
            if (SubnetCalculator.IsLinkLocal(address) != linkLocal) continue;
            // Large networks are sampled around the local address, never broadened beyond the real mask.
            var effectivePrefix = Math.Max(prefix, 24);
            var network = SubnetCalculator.NetworkAddress(address, effectivePrefix);
            ranges.Add(EnumeratePrivateRange(network, effectivePrefix));
        }
        return ranges;
    }

    private static IEnumerable<IPAddress> EnumeratePrivateRange(IPAddress network, int prefixLength)
    {
        if (prefixLength == 32) yield break;
        if (prefixLength == 31)
        {
            var value = ToUInt32(network.GetAddressBytes());
            yield return FromUInt32(value);
            yield return FromUInt32(value + 1);
            yield break;
        }
        var hostBits = 32 - prefixLength;
        var maxHosts = Math.Min((1L << hostBits) - 1, 257L);
        var networkValue = ToUInt32(network.GetAddressBytes());
        for (long host = 1; host < maxHosts && host <= 256; host++)
            yield return FromUInt32(networkValue | (uint)host);
    }

    private static uint ToUInt32(byte[] bytes)
        => (uint)(bytes[0] << 24 | bytes[1] << 16 | bytes[2] << 8 | bytes[3]);

    private static IPAddress FromUInt32(uint value)
        => new(new[] { (byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value });

    // ------------------------------------------------------------------ passive neighbors

    private async Task<Dictionary<string, NeighborEntry>> CollectNeighborsAsync(
        IReadOnlyList<NetworkInterfaceInfo> interfaces,
        CancellationToken cancellationToken)
    {
        var result = new Dictionary<string, NeighborEntry>(StringComparer.Ordinal);
        IReadOnlyList<NeighborEntry> neighbors;
        try { neighbors = await _neighbors.GetNeighborsAsync(cancellationToken); }
        catch (OperationCanceledException) { throw; }
        catch (Exception exception) { _logger.LogDebug(exception, "Passive neighbor collection failed"); return result; }

        foreach (var entry in neighbors)
        {
            if (!IsWithinAnyInterface(entry.Address, interfaces)) continue;
            result.TryAdd(entry.Address.ToString(), entry);
        }
        return result;
    }

    private static bool IsWithinAnyInterface(IPAddress address, IReadOnlyList<NetworkInterfaceInfo> interfaces)
        => interfaces.Any(info => info.SourceFor(address) is not null);

    private static (IPAddress Network, int Prefix)? FindSubnetFor(NetworkInterfaceInfo info, IPAddress address)
    {
        foreach (var (source, prefix) in info.LocalSubnets.OrderByDescending(pair => pair.Prefix))
            if (SubnetCalculator.Contains(source, prefix, address))
                return (SubnetCalculator.NetworkAddress(source, prefix), prefix);
        return null;
    }

    // ------------------------------------------------------------------ plan + probing

    private sealed record ProbeTarget(
        IPAddress Address,
        NetworkInterfaceInfo Interface,
        string? MacAddress,
        IReadOnlyList<string> Evidence,
        bool IsKnown);

    private static string CandidateKey(IPAddress address, NetworkInterfaceInfo info) => $"{address}|{info.Id}";

    private List<ProbeTarget> BuildProbePlan(
        IReadOnlyList<(IPAddress Address, NetworkInterfaceInfo Interface)> targets,
        IReadOnlyDictionary<string, NeighborEntry> neighbors,
        IReadOnlyCollection<IPAddress> knownAddresses,
        IReadOnlyList<NetworkInterfaceInfo> interfaces)
    {
        var byAddress = new Dictionary<string, ProbeTarget>(StringComparer.Ordinal);
        var order = new List<string>();

        void Add(ProbeTarget target)
        {
            if (byAddress.Count >= _maxCandidatesPerScan) return;
            var key = CandidateKey(target.Address, target.Interface);
            if (byAddress.ContainsKey(key)) return;
            byAddress[key] = target;
            order.Add(key);
        }

        // Priority 1: previously registered device addresses (probing is explicitly authorized).
        foreach (var known in knownAddresses.Distinct())
        {
            if (!SubnetCalculator.IsPrivateOrLinkLocal(known) || known.Equals(IPAddress.Loopback)) continue;
            var iface = FindInterfaceFor(known, interfaces);
            if (iface is null) continue;
            Add(new ProbeTarget(known, iface, null, new[] { "registered" }, true));
        }

        // Priority 2: fresh neighbor / ARP entries (with MAC evidence).
        foreach (var neighbor in neighbors.Values)
        {
            var iface = FindInterfaceFor(neighbor.Address, interfaces);
            if (iface is null) continue;
            Add(new ProbeTarget(neighbor.Address, iface, neighbor.MacAddress, new[] { neighbor.EvidenceSource }, false));
        }

        // Priority 3: generic bounded subnet probing (lowest priority).
        foreach (var (address, iface) in targets)
        {
            Add(new ProbeTarget(address, iface, null, Array.Empty<string>(), false));
            if (byAddress.Count >= _maxCandidatesPerScan) break;
        }

        return order.Select(key => byAddress[key]).ToList();
    }

    private static NetworkInterfaceInfo? FindInterfaceFor(IPAddress address, IReadOnlyList<NetworkInterfaceInfo> interfaces)
    {
        foreach (var info in interfaces)
            if (info.SourceFor(address) is not null && !info.IPv4Addresses.Contains(address)) return info;
        return null;
    }

    private async Task<(Dictionary<string, List<int>> OpenPorts, bool Completed)> ProbeAsync(IReadOnlyList<ProbeTarget> plan, CancellationToken cancellationToken, Action<int, int>? reportProgress)
    {
        var openPorts = new ConcurrentDictionary<string, ConcurrentBag<int>>(StringComparer.Ordinal);

        var probes = new List<(ProbeTarget Target, int Port)>();
        foreach (var port in _ports)
        {
            foreach (var target in plan)
            {
                probes.Add((target, port));
                if (probes.Count >= MaxTotalProbes) break;
            }
            if (probes.Count >= MaxTotalProbes) break;
        }

        using var semaphore = new SemaphoreSlim(_maxConcurrentProbes, _maxConcurrentProbes);
        int completedCount = 0;
        var progressGate = new object();
        reportProgress?.Invoke(0, probes.Count);
        void Completed()
        {
            lock (progressGate) reportProgress?.Invoke(++completedCount, probes.Count);
        }
        var tasks = probes.Select(probe => ProbeOneAsync(probe, openPorts, semaphore, cancellationToken, Completed)).ToList();
        await Task.WhenAll(tasks);

        var completed = !cancellationToken.IsCancellationRequested;
        return (openPorts.ToDictionary(pair => pair.Key, pair => pair.Value.OrderBy(p => p).ToList(), StringComparer.Ordinal), completed);
    }

    private async Task ProbeOneAsync(
        (ProbeTarget Target, int Port) probe,
        ConcurrentDictionary<string, ConcurrentBag<int>> openPorts,
        SemaphoreSlim semaphore,
        CancellationToken cancellationToken, Action completed)
    {
        try { await semaphore.WaitAsync(cancellationToken); }
        catch (OperationCanceledException) { return; } // scan cancelled or deadline elapsed
        try
        {
            var source = probe.Target.Interface.SourceFor(probe.Target.Address);
            if (source is null) return;
            var outcome = await ProbePortAsync(probe.Target.Address, probe.Port, source, _probeTimeout, cancellationToken);
            if (outcome == ProbeOutcome.Connected)
                openPorts.GetOrAdd(CandidateKey(probe.Target.Address, probe.Target.Interface), _ => new ConcurrentBag<int>()).Add(probe.Port);
            if (outcome != ProbeOutcome.Cancelled && !cancellationToken.IsCancellationRequested) completed();
        }
        catch (OperationCanceledException)
        {
            // Scan cancelled or deadline elapsed — stop probing.
        }
        finally
        {
            semaphore.Release();
        }
    }

    public virtual async Task<ProbeOutcome> ProbePortAsync(IPAddress address, int port, IPAddress? sourceAddress, TimeSpan timeout, CancellationToken cancellationToken)
    {
        if (ProbeDelay > TimeSpan.Zero) await Task.Delay(ProbeDelay, cancellationToken);
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(timeout);
        try
        {
            using var tcpClient = sourceAddress is null ? new TcpClient() : new TcpClient(new IPEndPoint(sourceAddress, 0));
            await tcpClient.ConnectAsync(address, port, timeoutCts.Token);
            return ProbeOutcome.Connected;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return ProbeOutcome.TimedOut;
        }
        catch (OperationCanceledException)
        {
            return ProbeOutcome.Cancelled;
        }
        catch (SocketException exception)
        {
            return exception.SocketErrorCode switch
            {
                SocketError.ConnectionRefused => ProbeOutcome.Refused,
                SocketError.NetworkUnreachable => ProbeOutcome.NetworkUnreachable,
                SocketError.HostUnreachable => ProbeOutcome.HostUnreachable,
                SocketError.TimedOut => ProbeOutcome.TimedOut,
                _ => ProbeOutcome.Unknown
            };
        }
        catch
        {
            return ProbeOutcome.Unknown;
        }
    }

    // ------------------------------------------------------------------ candidate construction

    private IEnumerable<NetworkCandidate> BuildCandidates(
        IReadOnlyList<ProbeTarget> plan,
        IReadOnlyDictionary<string, List<int>> openPorts)
    {
        var candidates = new List<NetworkCandidate>();
        foreach (var target in plan)
        {
            var key = CandidateKey(target.Address, target.Interface);
            openPorts.TryGetValue(key, out var ports);
            ports ??= new List<int>();

            var evidence = new List<string>(target.Evidence);
            evidence.AddRange(ports.Select(port => $"tcp-{port}"));

            var hints = ports.Select(port => PortHints.TryGetValue(port, out var hint) ? hint : $"tcp-{port}").Distinct().ToList();
            var isReachable = ports.Count > 0;
            var isPossibleBiometric = ports.Any(port => port is 4370 or 37777);

            CandidateType type;
            CandidateReachability reachability;
            string? suggestedAction;
            if (target.IsKnown)
            {
                type = isReachable ? CandidateType.KnownRegisteredDevice : CandidateType.UnreachableKnownDevice;
                reachability = isReachable ? CandidateReachability.Reachable : CandidateReachability.Unreachable;
                suggestedAction = isReachable
                    ? "Registered device is reachable. Run a connection test to confirm credentials and synchronization."
                    : "Previously registered device did not respond. Check its address, power and network path.";
            }
            else if (isPossibleBiometric)
            {
                type = CandidateType.UnverifiedBiometricCandidate;
                reachability = CandidateReachability.Reachable;
                suggestedAction = "Possible biometric terminal on a known vendor port. Verify the protocol before registering.";
            }
            else if (isReachable)
            {
                type = CandidateType.UnverifiedNetworkDevice;
                reachability = CandidateReachability.Reachable;
                suggestedAction = "Reachable network candidate. An open port does not prove biometric compatibility.";
            }
            else if (target.MacAddress is not null)
            {
                type = CandidateType.UnverifiedNetworkDevice;
                reachability = CandidateReachability.Unknown;
                suggestedAction = "Seen in the neighbor table but not reachable on a probed port. Stale ARP entries are not proof of connectivity.";
            }
            else
            {
                continue; // no evidence — do not emit a candidate.
            }

            var primaryPort = ports.Count > 0 ? _ports.FirstOrDefault(ports.Contains) : 0;
            var primaryHint = ports.Count > 0 ? (PortHints.TryGetValue(primaryPort, out var hint) ? hint : $"tcp-{primaryPort}") : null;

            candidates.Add(new NetworkCandidate(target.Address, ports.Count > 0 ? primaryPort : null, primaryHint, target.Interface, type, null)
            {
                MacAddress = target.MacAddress,
                ObservedOpenPorts = ports,
                EvidenceSources = evidence.Distinct().ToList(),
                ProtocolHints = hints,
                Reachability = reachability,
                SuggestedAction = suggestedAction,
                Subnet = DescribeSubnet(target.Interface, target.Address)
            });
        }
        return candidates;
    }

    private static string DescribeSubnet(NetworkInterfaceInfo info, IPAddress address)
    {
        var subnet = FindSubnetFor(info, address);
        return subnet is null ? string.Empty : $"{subnet.Value.Network}/{subnet.Value.Prefix}";
    }
}
