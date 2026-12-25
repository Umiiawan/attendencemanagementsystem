using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using AttendanceSystem.Application.Common.Network;
using AttendanceSystem.Application.Common.Network.Discovery;
using Microsoft.Extensions.Logging;

namespace AttendanceSystem.Infrastructure.Network.Discovery;

internal static class DiscoverySourceGuard
{
    /// <summary>Accepts only private/link-local responses that fall within the scanned interface subnet.</summary>
    public static bool IsAuthorizedSource(IPAddress source, NetworkInterfaceInfo interfaceInfo)
    {
        if (source.AddressFamily != AddressFamily.InterNetwork) return false;
        if (!SubnetCalculator.IsPrivateOrLinkLocal(source) || source.Equals(IPAddress.Loopback)) return false;
        return interfaceInfo.SourceFor(source) is not null;
    }
}

/// <summary>
/// Standards-based mDNS/DNS-SD discovery (RFC 6762/6763). Sends a bounded link-local query and parses
/// safe DNS responses. Responses are evidence only and never prove biometric compatibility.
/// </summary>
public sealed class MdnsDiscoveryProvider(ILogger<MdnsDiscoveryProvider> logger) : IDiscoveryProvider
{
    private static readonly IPAddress MulticastAddress = IPAddress.Parse("224.0.0.251");

    public async Task<IEnumerable<NetworkCandidate>> DiscoverAsync(NetworkInterfaceInfo interfaceInfo, CancellationToken cancellationToken)
    {
        var local = interfaceInfo.LocalSubnets.Select(pair => pair.Address).FirstOrDefault();
        if (local is null) return Array.Empty<NetworkCandidate>();

        var packets = await UdpMulticastExchange.SendAndCollectAsync(
            local, MulticastAddress, 5353, BuildQuery(), TimeSpan.FromMilliseconds(1200), 32, 32_768, cancellationToken);
        var evidences = MdnsResponseParser.Parse(packets.Select(p => (byte[]?)p.Data));

        var candidates = new List<NetworkCandidate>();
        foreach (var evidence in evidences)
        {
            if (!DiscoverySourceGuard.IsAuthorizedSource(evidence.Address, interfaceInfo)) continue;
            var hints = new List<string>();
            foreach (var source in evidence.Services.Concat(evidence.Text))
            {
                if (source.Contains("_http._tcp", StringComparison.OrdinalIgnoreCase)) hints.Add("http");
                else if (source.Contains("_https._tcp", StringComparison.OrdinalIgnoreCase)) hints.Add("https");
            }
            candidates.Add(new NetworkCandidate(evidence.Address, null, hints.FirstOrDefault(), interfaceInfo, CandidateType.UnverifiedNetworkDevice)
            {
                EvidenceSources = new[] { "mdns" },
                ProtocolHints = hints.Distinct().ToList(),
                HostName = evidence.HostName,
                Reachability = CandidateReachability.Unknown,
                SuggestedAction = "Answered an mDNS/DNS-SD query. This is service evidence, not protocol verification."
            });
        }
        logger.LogDebug("mDNS discovery found {Count} candidate(s) on {Interface}", candidates.Count, interfaceInfo.Name);
        return candidates;
    }

    private static byte[] BuildQuery()
    {
        var bytes = new List<byte>
        {
            0, 0,       // transaction id
            0, 0,       // flags (standard query)
            0, 2,       // two questions
            0, 0, 0, 0, 0, 0
        };
        AppendQuestion(bytes, "_services._dns-sd._udp.local");
        AppendQuestion(bytes, "_http._tcp.local");
        return bytes.ToArray();
    }

    private static void AppendQuestion(List<byte> bytes, string name)
    {
        foreach (var label in name.Split('.'))
        {
            var raw = Encoding.ASCII.GetBytes(label);
            bytes.Add((byte)raw.Length);
            bytes.AddRange(raw);
        }
        bytes.Add(0);
        bytes.AddRange(new byte[] { 0, 12, 0x80, 0x01 }); // PTR, IN, QU (unicast response)
    }
}

/// <summary>
/// Standards-based SSDP/UPnP discovery (M-SEARCH). LOCATION is recorded as evidence and never fetched.
/// </summary>
public sealed class SsdpDiscoveryProvider(ILogger<SsdpDiscoveryProvider> logger) : IDiscoveryProvider
{
    private static readonly IPAddress MulticastAddress = IPAddress.Parse("239.255.255.250");

    public async Task<IEnumerable<NetworkCandidate>> DiscoverAsync(NetworkInterfaceInfo interfaceInfo, CancellationToken cancellationToken)
    {
        var local = interfaceInfo.LocalSubnets.Select(pair => pair.Address).FirstOrDefault();
        if (local is null) return Array.Empty<NetworkCandidate>();

        var request = Encoding.ASCII.GetBytes(
            "M-SEARCH * HTTP/1.1\r\nHOST: 239.255.255.250:1900\r\nMAN: \"ssdp:discover\"\r\nMX: 1\r\nST: ssdp:all\r\n\r\n");
        var packets = await UdpMulticastExchange.SendAndCollectAsync(
            local, MulticastAddress, 1900, request, TimeSpan.FromMilliseconds(1200), 64, 65_536, cancellationToken);

        var candidates = new List<NetworkCandidate>();
        foreach (var (data, source) in packets)
        {
            if (!DiscoverySourceGuard.IsAuthorizedSource(source.Address, interfaceInfo)) continue;
            var evidence = SsdpResponseParser.Parse(Encoding.UTF8.GetString(data));
            if (evidence is null) continue;
            var hints = new List<string> { "upnp" };
            if (evidence.Server is not null && evidence.Server.Length <= 128) hints.Add("server:" + evidence.Server);
            candidates.Add(new NetworkCandidate(source.Address, null, "upnp", interfaceInfo, CandidateType.UnverifiedNetworkDevice)
            {
                EvidenceSources = new[] { "ssdp" },
                ProtocolHints = hints.Take(4).ToList(),
                Reachability = CandidateReachability.Unknown,
                SuggestedAction = "Responded to SSDP. Advertised LOCATION was not fetched; verify the protocol before registering."
            });
        }
        logger.LogDebug("SSDP discovery found {Count} candidate(s) on {Interface}", candidates.Count, interfaceInfo.Name);
        return candidates;
    }
}

/// <summary>
/// Standards-based ONVIF WS-Discovery (SOAP Probe/ProbeMatches). Advertised XAddrs are evidence only
/// and are never fetched here. An ONVIF response does not imply attendance capability.
/// </summary>
public sealed class OnvifWsDiscoveryProvider(ILogger<OnvifWsDiscoveryProvider> logger) : IDiscoveryProvider
{
    private static readonly IPAddress MulticastAddress = IPAddress.Parse("239.255.255.250");

    public async Task<IEnumerable<NetworkCandidate>> DiscoverAsync(NetworkInterfaceInfo interfaceInfo, CancellationToken cancellationToken)
    {
        var local = interfaceInfo.LocalSubnets.Select(pair => pair.Address).FirstOrDefault();
        if (local is null) return Array.Empty<NetworkCandidate>();

        var payload = Encoding.UTF8.GetBytes(BuildProbe());
        var packets = await UdpMulticastExchange.SendAndCollectAsync(
            local, MulticastAddress, 3702, payload, TimeSpan.FromMilliseconds(1400), 64, 131_072, cancellationToken);

        var candidates = new List<NetworkCandidate>();
        foreach (var (data, source) in packets)
        {
            if (!DiscoverySourceGuard.IsAuthorizedSource(source.Address, interfaceInfo)) continue;
            var matches = OnvifProbeMatchParser.Parse(Encoding.UTF8.GetString(data));
            if (matches.Count == 0) continue;
            candidates.Add(new NetworkCandidate(source.Address, null, "onvif", interfaceInfo, CandidateType.UnverifiedNetworkDevice)
            {
                EvidenceSources = new[] { "onvif-ws-discovery" },
                ProtocolHints = new[] { "onvif", "camera-or-nvr" },
                Reachability = CandidateReachability.Unknown,
                SuggestedAction = "Responded to ONVIF WS-Discovery. Attendance capability is not implied; verify before registering."
            });
        }
        logger.LogDebug("ONVIF discovery found {Count} candidate(s) on {Interface}", candidates.Count, interfaceInfo.Name);
        return candidates;
    }

    private static string BuildProbe()
    {
        var messageId = "urn:uuid:" + Guid.NewGuid();
        return $"""
            <?xml version="1.0" encoding="UTF-8"?>
            <s:Envelope xmlns:s="http://www.w3.org/2003/05/soap-envelope"
                        xmlns:a="http://schemas.xmlsoap.org/ws/2004/08/addressing"
                        xmlns:d="http://schemas.xmlsoap.org/ws/2005/04/discovery"
                        xmlns:dn="http://www.onvif.org/ver10/network/wsdl">
              <s:Header>
                <a:Action s:mustUnderstand="1">http://schemas.xmlsoap.org/ws/2005/04/discovery/Probe</a:Action>
                <a:MessageID>{messageId}</a:MessageID>
                <a:To s:mustUnderstand="1">urn:schemas-xmlsoap-org:ws:2005:04:discovery</a:To>
              </s:Header>
              <s:Body>
                <d:Probe>
                  <d:Types>dn:NetworkVideoTransmitter</d:Types>
                </d:Probe>
              </s:Body>
            </s:Envelope>
            """;
    }
}
