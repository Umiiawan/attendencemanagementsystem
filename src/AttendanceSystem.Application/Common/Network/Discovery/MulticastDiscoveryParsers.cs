using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace AttendanceSystem.Application.Common.Network.Discovery;

public enum DnsRecordType
{
    A = 1,
    Ptr = 12,
    Txt = 16,
    Aaaa = 28,
    Srv = 33
}

public sealed record DnsRecord(
    string Name,
    int Type,
    int Ttl,
    string? Target,
    IPAddress? Address,
    int? Port,
    IReadOnlyList<string>? Text);

/// <summary>
/// Bounded DNS message parser used for mDNS/DNS-SD evidence. Validates compression pointers
/// (bounds + loop/hop guards), record sizes and total records. Never throws on malformed input.
/// </summary>
public static class DnsMessageParser
{
    private const int MaxRecords = 512;
    private const int MaxNameLength = 255;
    private const int MaxJumps = 16;

    public static IReadOnlyList<DnsRecord> Parse(byte[]? message)
    {
        var records = new List<DnsRecord>();
        if (message is null || message.Length < 12) return records;

        var qd = ReadU16(message, 4);
        var an = ReadU16(message, 6);
        var ns = ReadU16(message, 8);
        var ar = ReadU16(message, 10);
        if (qd > MaxRecords || an > MaxRecords || ns > MaxRecords || ar > MaxRecords) return records;

        var offset = 12;
        for (var i = 0; i < qd; i++)
        {
            if (!TryReadName(message, ref offset, out _)) return records;
            if (offset + 4 > message.Length) return records;
            offset += 4;
        }

        var total = an + ns + ar;
        for (var i = 0; i < total && records.Count < MaxRecords; i++)
        {
            if (!TryReadName(message, ref offset, out var name)) break;
            if (offset + 10 > message.Length) break;

            var type = ReadU16(message, offset);
            offset += 2;
            offset += 2; // class
            var ttl = (int)ReadU32(message, offset);
            offset += 4;
            var rdLength = ReadU16(message, offset);
            offset += 2;
            if (rdLength < 0 || offset + rdLength > message.Length) break;

            var rdataStart = offset;
            records.Add(ParseRecord(message, name, type, ttl, rdataStart, rdLength));
            offset += rdLength;
        }

        return records;
    }

    private static DnsRecord ParseRecord(byte[] message, string name, int type, int ttl, int rdataStart, int rdLength)
    {
        switch ((DnsRecordType)type)
        {
            case DnsRecordType.A when rdLength == 4:
                return new DnsRecord(name, type, ttl, null, new IPAddress(message.AsSpan(rdataStart, 4).ToArray()), null, null);
            case DnsRecordType.Ptr:
            {
                var pos = rdataStart;
                return TryReadName(message, ref pos, out var target)
                    ? new DnsRecord(name, type, ttl, target, null, null, null)
                    : new DnsRecord(name, type, ttl, null, null, null, null);
            }
            case DnsRecordType.Srv when rdLength >= 7:
            {
                var port = (message[rdataStart + 4] << 8) | message[rdataStart + 5];
                var pos = rdataStart + 6;
                return TryReadName(message, ref pos, out var target)
                    ? new DnsRecord(name, type, ttl, target, null, port, null)
                    : new DnsRecord(name, type, ttl, null, null, port, null);
            }
            case DnsRecordType.Txt:
            {
                var texts = new List<string>();
                var pos = rdataStart;
                var end = rdataStart + rdLength;
                while (pos < end && texts.Count < 32)
                {
                    var len = message[pos++];
                    if (pos + len > end) break;
                    texts.Add(Encoding.UTF8.GetString(message, pos, len));
                    pos += len;
                }
                return new DnsRecord(name, type, ttl, null, null, null, texts);
            }
            default:
                return new DnsRecord(name, type, ttl, null, null, null, null);
        }
    }

    private static bool TryReadName(byte[] message, ref int offset, out string name)
    {
        name = string.Empty;
        var labels = new List<string>();
        var pos = offset;
        var jumped = false;
        var jumps = 0;
        var hops = 0;
        var visited = new HashSet<int>();

        while (true)
        {
            if (++hops > 128 || pos < 0 || pos >= message.Length) return false;
            var length = message[pos];

            if (length == 0)
            {
                pos++;
                break;
            }

            if ((length & 0xC0) == 0xC0)
            {
                if (pos + 1 >= message.Length) return false;
                var pointer = ((length & 0x3F) << 8) | message[pos + 1];
                if (pointer >= message.Length || pointer < 12) return false;
                if (++jumps > MaxJumps) return false;
                if (!visited.Add(pointer)) return false; // pointer loop
                if (!jumped) { offset = pos + 2; jumped = true; }
                pos = pointer;
                continue;
            }

            if ((length & 0xC0) != 0) return false; // reserved label type
            pos++;
            if (pos + length > message.Length) return false;
            labels.Add(Encoding.ASCII.GetString(message, pos, length));
            pos += length;

            if (labels.Sum(l => l.Length + 1) > MaxNameLength) return false;
        }

        if (!jumped) offset = pos;
        name = string.Join(".", labels);
        return true;
    }

    private static ushort ReadU16(byte[] data, int offset)
        => offset + 1 < data.Length ? (ushort)((data[offset] << 8) | data[offset + 1]) : (ushort)0;

    private static uint ReadU32(byte[] data, int offset)
        => offset + 3 < data.Length
            ? ((uint)data[offset] << 24) | ((uint)data[offset + 1] << 16) | ((uint)data[offset + 2] << 8) | data[offset + 3]
            : 0u;
}

public sealed record MdnsEvidence(IPAddress Address, string? HostName, IReadOnlyList<string> Services, IReadOnlyList<string> Text);

/// <summary>Builds mDNS/DNS-SD evidence candidates from one or more bounded response packets.</summary>
public static class MdnsResponseParser
{
    public static IReadOnlyList<MdnsEvidence> Parse(IEnumerable<byte[]?> packets)
    {
        var records = new List<DnsRecord>();
        foreach (var packet in packets)
            records.AddRange(DnsMessageParser.Parse(packet));

        var services = records
            .Where(r => r.Type == (int)DnsRecordType.Ptr && r.Target is not null)
            .Select(r => r.Target!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(32)
            .ToList();
        var texts = records
            .Where(r => r.Type == (int)DnsRecordType.Txt)
            .SelectMany(r => r.Text ?? Array.Empty<string>())
            .Where(t => t.Length <= 256)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(64)
            .ToList();
        var hostNames = records
            .Where(r => r.Type == (int)DnsRecordType.Srv && r.Target is not null)
            .Select(r => r.Target!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(16)
            .ToList();

        return records
            .Where(r => r.Type == (int)DnsRecordType.A && r.Address is not null)
            .Select(r => r.Address!)
            .Distinct()
            .Take(64)
            .Select(address => new MdnsEvidence(address, hostNames.FirstOrDefault(), services, texts))
            .ToList();
    }
}

public sealed record SsdpEvidence(string? Usn, string? St, string? Server, string? Location);

/// <summary>Safe SSDP/UPnP discovery response parser. LOCATION is recorded as evidence only and never fetched here.</summary>
public static class SsdpResponseParser
{
    public static SsdpEvidence? Parse(string? response)
    {
        if (string.IsNullOrWhiteSpace(response) || response.Length > 16_384) return null;
        var lines = response.Split('\n');
        if (lines.Length == 0 || !lines[0].TrimStart().StartsWith("HTTP/1.1 200", StringComparison.OrdinalIgnoreCase)) return null;

        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 1; i < lines.Length && headers.Count < 64; i++)
        {
            var line = lines[i].Trim();
            if (line.Length == 0) continue;
            var index = line.IndexOf(':');
            if (index <= 0) continue;
            var key = line[..index].Trim();
            var value = line[(index + 1)..].Trim();
            if (key.Length is > 0 and <= 100 && value.Length <= 2048)
                headers[key] = value;
        }

        return new SsdpEvidence(
            headers.GetValueOrDefault("USN"),
            headers.GetValueOrDefault("ST"),
            headers.GetValueOrDefault("SERVER"),
            headers.GetValueOrDefault("LOCATION"));
    }
}

public sealed record OnvifProbeMatch(string? EndpointReference, IReadOnlyList<string> Types, IReadOnlyList<string> Scopes, IReadOnlyList<string> XAddrs);

/// <summary>
/// Safe ONVIF WS-Discovery ProbeMatches parser. DTD processing is prohibited and no external
/// resolver is used. Advertised XAddrs are returned as evidence only and never fetched here.
/// </summary>
public static class OnvifProbeMatchParser
{
    private const int MaxDocumentCharacters = 1_000_000;

    public static IReadOnlyList<OnvifProbeMatch> Parse(string? xml)
    {
        if (string.IsNullOrWhiteSpace(xml)) return Array.Empty<OnvifProbeMatch>();

        try
        {
            var settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                MaxCharactersInDocument = MaxDocumentCharacters
            };
            using var reader = XmlReader.Create(new StringReader(xml), settings);
            var document = XDocument.Load(reader, LoadOptions.None);

            return document.Descendants()
                .Where(e => e.Name.LocalName == "ProbeMatch")
                .Take(64)
                .Select(match => new OnvifProbeMatch(
                    match.Descendants().FirstOrDefault(e => e.Name.LocalName == "Address")?.Value?.Trim(),
                    Split(match.Descendants().FirstOrDefault(e => e.Name.LocalName == "Types")?.Value),
                    Split(match.Descendants().FirstOrDefault(e => e.Name.LocalName == "Scopes")?.Value),
                    Split(match.Descendants().FirstOrDefault(e => e.Name.LocalName == "XAddrs")?.Value)))
                .Where(match => !string.IsNullOrWhiteSpace(match.EndpointReference)
                    || match.XAddrs.Count > 0
                    || match.Types.Count > 0
                    || match.Scopes.Count > 0)
                .ToList();
        }
        catch (Exception exception) when (exception is XmlException or InvalidOperationException or System.Xml.XPath.XPathException)
        {
            return Array.Empty<OnvifProbeMatch>();
        }
    }

    private static IReadOnlyList<string> Split(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return Array.Empty<string>();
        return value.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(item => item.Length <= 2048)
            .Take(64)
            .ToList();
    }
}
