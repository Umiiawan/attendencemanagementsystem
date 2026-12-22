using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using AttendanceSystem.Application.Common.Network;

namespace AttendanceSystem.Application.Common.Network.Discovery;

public class BoundedNetworkDiscovery : IDiscoveryProvider
{
    private readonly ILogger<BoundedNetworkDiscovery> _logger;
    private readonly int _maxConcurrentProbes;
    private readonly int _maxCandidatesPerScan;

    public BoundedNetworkDiscovery(ILogger<BoundedNetworkDiscovery> logger)
    {
        _logger = logger;
        _maxConcurrentProbes = 16;
        _maxCandidatesPerScan = 256;
    }

    public int MaxConcurrentProbes => _maxConcurrentProbes;
    public int MaxTargetsPerScan => _maxCandidatesPerScan;

    public async Task<IEnumerable<NetworkCandidate>> DiscoverAsync(
        NetworkInterfaceInfo interfaceInfo,
        CancellationToken cancellationToken)
        => await DiscoverAsync(new[] { interfaceInfo }, cancellationToken);

    /// <summary>Batch scan with one global 256-address / 16-probe budget across every authorized interface.</summary>
    public async Task<IEnumerable<NetworkCandidate>> DiscoverAsync(
        IEnumerable<NetworkInterfaceInfo> interfaces,
        CancellationToken cancellationToken)
    {
        var targets = CollectTargets(interfaces);
        if (targets.Count == 0) return Array.Empty<NetworkCandidate>();

        var candidates = new ConcurrentBag<NetworkCandidate>();
        using var globalSemaphore = new SemaphoreSlim(_maxConcurrentProbes, _maxConcurrentProbes);
        var tasks = targets.Select(target => ProbeAddressAsync(target.Address, target.Interface, globalSemaphore, candidates, cancellationToken)).ToList();
        await Task.WhenAll(tasks);
        return candidates.OrderBy(c => c.Address.ToString(), StringComparer.Ordinal);
    }

    public IReadOnlyList<IPAddress> GetAuthorizedTargets(IReadOnlyList<NetworkInterfaceInfo> interfaces)
        => CollectTargets(interfaces).Select(x => x.Address).ToList();

    private List<(IPAddress Address, NetworkInterfaceInfo Interface)> CollectTargets(IEnumerable<NetworkInterfaceInfo> interfaces)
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
                    if (seen.Add(address.ToString())) targets.Add((address, interfaceInfo));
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
        foreach (var address in interfaceInfo.IPv4Addresses)
        {
            if (address.AddressFamily != AddressFamily.InterNetwork) continue;
            if (address.Equals(IPAddress.Loopback)) continue;
            if (IsPublicOrMulticast(address)) continue;
            if (IsLinkLocal(address))
            {
                ranges.Add(EnumerateLinkLocalRange(address));
                continue;
            }
            var prefix = interfaceInfo.IPv4PrefixLengths.Count > 0 ? interfaceInfo.IPv4PrefixLengths[0] : 24;
            prefix = Math.Clamp(prefix, 8, 32);
            var network = CalculateNetworkAddress(address, prefix);
            ranges.Add(EnumeratePrivateRange(network, prefix));
        }
        return ranges;
    }

    private static bool IsPublicOrMulticast(IPAddress address)
    {
        var b = address.GetAddressBytes();
        if (b.Length != 4) return true;
        if (b[0] >= 224 && b[0] <= 239) return true; // multicast
        if (SubnetCalculator.IsPrivateOrLinkLocal(address)) return false;
        return true;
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

    private async Task ProbeAddressAsync(
        IPAddress target,
        NetworkInterfaceInfo interfaceInfo,
        SemaphoreSlim globalSemaphore,
        ConcurrentBag<NetworkCandidate> candidates,
        CancellationToken cancellationToken)
    {
        await globalSemaphore.WaitAsync(cancellationToken);
        try
        {
            await ProbeCoreAsync(target, interfaceInfo, candidates, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogDebug(ex, "Probe failed for {Address}", target);
        }
        finally
        {
            globalSemaphore.Release();
        }
    }

    protected virtual async Task ProbeCoreAsync(IPAddress target, NetworkInterfaceInfo interfaceInfo,
        ConcurrentBag<NetworkCandidate> candidates, CancellationToken cancellationToken)
    {
        if (await IsPortOpen(target, 80, 1000, cancellationToken))
        {
            candidates.Add(new NetworkCandidate(
                target, 80, "tcp", interfaceInfo, CandidateType.UnverifiedNetworkDevice,
                "unverified"));
        }
    }

    private static async Task<bool> IsPortOpen(IPAddress address, int port, int timeoutMs, CancellationToken cancellationToken)
    {
        try
        {
            using var tcpClient = new TcpClient();
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(timeoutMs);
            await tcpClient.ConnectAsync(address, port, cts.Token);
            return true;
        }
        catch
        {
            return false;
        }
    }
}
