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

    public async Task<IEnumerable<NetworkCandidate>> DiscoverAsync(
        NetworkInterfaceInfo interfaceInfo,
        CancellationToken cancellationToken)
    {
        var permittedRanges = CalculatePermittedRanges(interfaceInfo);
        if (permittedRanges.Count == 0)
            return Array.Empty<NetworkCandidate>();

        var candidates = new ConcurrentBag<NetworkCandidate>();
        var tasks = new List<Task>();
        var globalSemaphore = new SemaphoreSlim(_maxConcurrentProbes, _maxConcurrentProbes);
        var globalCounter = 0;

        foreach (var range in permittedRanges)
        {
            if (candidates.Count >= _maxCandidatesPerScan)
                break;

            foreach (var address in range)
            {
                if (globalCounter >= _maxCandidatesPerScan)
                    break;
                globalCounter++;
                tasks.Add(ProbeAddressAsync(address, interfaceInfo, globalSemaphore, candidates, cancellationToken));
            }
        }

        await Task.WhenAll(tasks);
        return candidates.OrderBy(c => c.Address.ToString());
    }

    private List<IEnumerable<IPAddress>> CalculatePermittedRanges(NetworkInterfaceInfo interfaceInfo)
    {
        var ranges = new List<IEnumerable<IPAddress>>();
        foreach (var address in interfaceInfo.IPv4Addresses)
        {
            if (IsPublicOrMulticast(address))
                continue;
            if (address.Equals(IPAddress.Loopback))
                continue;
            if (IsLinkLocal(address))
            {
                ranges.Add(EnumerateLinkLocalRange(address));
                continue;
            }
            var prefix = interfaceInfo.IPv4PrefixLengths.Count > 0 ? interfaceInfo.IPv4PrefixLengths[0] : 24;
            var network = CalculateNetworkAddress(address, prefix);
            ranges.Add(EnumeratePrivateRange(network, prefix));
        }
        return ranges.Distinct().ToList();
    }

    private bool IsPublicOrMulticast(IPAddress address)
    {
        var b = address.GetAddressBytes();
        if (b.Length == 4 && b[0] >= 224 && b[0] <= 239) return true; // multicast
        if (address.Equals(IPAddress.Loopback)) return false;
        // RFC 1918 or link-local = private
        if (SubnetCalculator.IsPrivateOrLinkLocal(address)) return false;
        return true;
    }

    private bool IsLinkLocal(IPAddress address) => SubnetCalculator.IsLinkLocal(address);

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

    private IEnumerable<IPAddress> EnumeratePrivateRange(IPAddress network, int prefixLength)
    {
        var hostBits = 32 - prefixLength;
        var hostCount = (int)Math.Min(1 << hostBits, _maxCandidatesPerScan);
        var baseUint = BitConverter.ToUInt32(network.GetAddressBytes(), 0);
        // Skip network address (host 0)
        for (int host = 1; host < hostCount && host < (1 << hostBits); host++)
        {
            var value = baseUint | (uint)host;
            yield return new IPAddress(BitConverter.GetBytes(value));
        }
    }

    private IEnumerable<IPAddress> EnumerateLinkLocalRange(IPAddress baseAddress)
    {
        var bytes = baseAddress.GetAddressBytes();
        var network = (uint)(bytes[0] << 24 | bytes[1] << 16);
        for (int host = 1; host <= _maxCandidatesPerScan; host++)
        {
            var value = network | (uint)(bytes[3]) | ((uint)host & 0xFF);
            yield return new IPAddress(BitConverter.GetBytes(value));
        }
    }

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
            if (await IsPortOpen(target, 80, 1000, cancellationToken))
            {
                candidates.Add(new NetworkCandidate(
                    target, 80, "tcp", interfaceInfo, CandidateType.UnverifiedNetworkDevice,
                    "unverified"));
            }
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
