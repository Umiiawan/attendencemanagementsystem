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
    public static readonly IReadOnlyList<int> DefaultPorts = new[] { 4370, 80, 443, 8000, 8080, 37777 };

    private static readonly IReadOnlyDictionary<int, string> PortHints = new Dictionary<int, string>
    {
        [4370] = "zkteco-tcp",
        [80] = "http",
        [443] = "https",
        [8000] = "http-alt",
        [8080] = "http-alt",
        [37777] = "dahua-tcp"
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
              TimeSpan.FromMilliseconds(800), TimeSpan.FromSeconds(60))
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
        var interfaceList = interfaces.Where(i => i is not null).ToList();
        if (interfaceList.Count == 0) return Array.Empty<NetworkCandidate>();

        using var deadlineCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadlineCts.CancelAfter(_scanDeadline);
        var token = deadlineCts.Token;

        var targets = CollectTargets(interfaceList);
        var neighbors = await CollectNeighborsAsync(interfaceList, token);
        var plan = BuildProbePlan(targets, neighbors, knownAddresses ?? Array.Empty<IPAddress>(), interfaceList);

        var openPorts = await ProbeAsync(plan, token);

        return BuildCandidates(plan, openPorts);
    }

    // ------------------------------------------------------------------ target collection

    private List<(IPAddress Address, NetworkInterfaceInfo Interface)> CollectTargets(IReadOnlyList<NetworkInterfaceInfo> interfaces)
    {
        var targets = new List<(IPAddress Address, NetworkInterfaceInfo Interface)>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var interfaceInfo in interfaces)
        {
            foreach (var range in CalculatePermittedRanges(interfaceInfo))
            {
                foreach (var address in range)
                {
                    if (targets.Count >= _maxCandidatesPerScan) break;
                    if (seen.Add(CandidateKey(address, interfaceInfo))) targets.Add((address, interfaceInfo));
                }
                if (targets.Count >= _maxCandidatesPerScan) break;
            }
            if (targets.Count >= _maxCandidatesPerScan) break;
        }
        return targets;
    }

    private List<IEnumerable<IPAddress>> CalculatePermittedRanges(NetworkInterfaceInfo interfaceInfo)
    {
        var ranges = new List<IEnumerable<IPAddress>>();
        for (var index = 0; index < interfaceInfo.IPv4Addresses.Count; index++)
        {
            var address = interfaceInfo.IPv4Addresses[index];
            if (address.AddressFamily != AddressFamily.InterNetwork) continue;
            if (address.Equals(IPAddress.Loopback)) continue;
            if (IsPublicOrMulticast(address)) continue;

            if (IsLinkLocal(address))
            {
                ranges.Add(EnumerateLinkLocalRange(address));
                continue;
            }

            var prefix = index < interfaceInfo.IPv4PrefixLengths.Count ? interfaceInfo.IPv4PrefixLengths[index] : 24;
            prefix = Math.Clamp(prefix, 8, 32);
            var network = CalculateNetworkAddress(address, prefix);
            ranges.Add(EnumeratePrivateRange(network, prefix));
        }
        return ranges;
    }

    private static bool IsPublicOrMulticast(IPAddress address)
    {
        var bytes = address.GetAddressBytes();
        if (bytes.Length != 4) return true;
        if (bytes[0] >= 224 && bytes[0] <= 239) return true; // multicast
        return !SubnetCalculator.IsPrivateOrLinkLocal(address);
    }

    private static bool IsLinkLocal(IPAddress address) => SubnetCalculator.IsLinkLocal(address);

    private static IPAddress CalculateNetworkAddress(IPAddress address, int prefixLength)
    {
        var bytes = address.GetAddressBytes();
        var network = new byte[4];
        var fullOctets = prefixLength / 8;
        Array.Copy(bytes, 0, network, 0, fullOctets);
        if (prefixLength % 8 > 0)
        {
            var mask = (byte)(0xFF << (8 - prefixLength % 8) & 0xFF);
            network[fullOctets] = (byte)(bytes[fullOctets] & mask);
        }
        return new IPAddress(network);
    }

    private static IEnumerable<IPAddress> EnumeratePrivateRange(IPAddress network, int prefixLength)
    {
        var hostBits = 32 - prefixLength;
        var maxHosts = Math.Min((1L << hostBits) - 1, 257L);
        var networkValue = ToUInt32(network.GetAddressBytes());
        for (long host = 1; host < maxHosts && host <= 256; host++)
            yield return FromUInt32(networkValue | (uint)host);
    }

    private static IEnumerable<IPAddress> EnumerateLinkLocalRange(IPAddress baseAddress)
    {
        // Never walk the full 169.254.0.0/16: stay on the current /24, at most 254 targets.
        var bytes = baseAddress.GetAddressBytes();
        var network = (uint)(bytes[0] << 24 | bytes[1] << 16 | bytes[2] << 8);
        for (uint host = 1; host < 255; host++)
            yield return FromUInt32(network | host);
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
        => interfaces.Any(info => FindSubnetFor(info, address) is not null);

    private static (IPAddress Network, int Prefix)? FindSubnetFor(NetworkInterfaceInfo info, IPAddress address)
    {
        for (var index = 0; index < info.IPv4Addresses.Count; index++)
        {
            var prefix = index < info.IPv4PrefixLengths.Count ? info.IPv4PrefixLengths[index] : 24;
            if (SubnetCalculator.Contains(SubnetCalculator.NetworkAddress(info.IPv4Addresses[index], prefix), prefix, address))
                return (SubnetCalculator.NetworkAddress(info.IPv4Addresses[index], prefix), prefix);
        }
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
            var key = CandidateKey(target.Address, target.Interface);
            if (byAddress.ContainsKey(key)) return;
            byAddress[key] = target;
            order.Add(key);
            if (byAddress.Count >= _maxCandidatesPerScan) return;
        }

        // Priority 1: previously registered device addresses (probing is explicitly authorized).
        foreach (var known in knownAddresses.Distinct())
        {
            var iface = FindInterfaceFor(known, interfaces) ?? interfaces[0];
            Add(new ProbeTarget(known, iface, null, new[] { "registered" }, true));
        }

        // Priority 2: fresh neighbor / ARP entries (with MAC evidence).
        foreach (var neighbor in neighbors.Values)
        {
            var iface = FindInterfaceFor(neighbor.Address, interfaces) ?? interfaces[0];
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
        {
            for (var index = 0; index < info.IPv4Addresses.Count; index++)
            {
                var prefix = index < info.IPv4PrefixLengths.Count ? info.IPv4PrefixLengths[index] : 24;
                if (SubnetCalculator.Contains(SubnetCalculator.NetworkAddress(info.IPv4Addresses[index], prefix), prefix, address))
                    return info;
            }
        }
        return null;
    }

    private async Task<Dictionary<string, List<int>>> ProbeAsync(IReadOnlyList<ProbeTarget> plan, CancellationToken cancellationToken)
    {
        var openPorts = new ConcurrentDictionary<string, ConcurrentBag<int>>(StringComparer.Ordinal);

        var probes = new List<(ProbeTarget Target, int Port)>();
        foreach (var target in plan)
        {
            foreach (var port in _ports)
            {
                probes.Add((target, port));
                if (probes.Count >= MaxTotalProbes) break;
            }
            if (probes.Count >= MaxTotalProbes) break;
        }

        using var semaphore = new SemaphoreSlim(_maxConcurrentProbes, _maxConcurrentProbes);
        var tasks = probes.Select(probe => ProbeOneAsync(probe, openPorts, semaphore, cancellationToken)).ToList();
        await Task.WhenAll(tasks);

        return openPorts.ToDictionary(pair => pair.Key, pair => pair.Value.OrderBy(p => p).ToList(), StringComparer.Ordinal);
    }

    private async Task ProbeOneAsync(
        (ProbeTarget Target, int Port) probe,
        ConcurrentDictionary<string, ConcurrentBag<int>> openPorts,
        SemaphoreSlim semaphore,
        CancellationToken cancellationToken)
    {
        await semaphore.WaitAsync(cancellationToken);
        try
        {
            var source = probe.Target.Interface.IPv4Addresses.FirstOrDefault();
            var outcome = await ProbePortAsync(probe.Target.Address, probe.Port, source, _probeTimeout, cancellationToken);
            if (outcome == ProbeOutcome.Connected)
                openPorts.GetOrAdd(CandidateKey(probe.Target.Address, probe.Target.Interface), _ => new ConcurrentBag<int>()).Add(probe.Port);
            else
                _logger.LogDebug("{Address}:{Port} probe outcome {Outcome}", probe.Target.Address, probe.Port, outcome);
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
        using var tcpClient = sourceAddress is null ? new TcpClient() : new TcpClient(new IPEndPoint(sourceAddress, 0));
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(timeout);
        try
        {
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
