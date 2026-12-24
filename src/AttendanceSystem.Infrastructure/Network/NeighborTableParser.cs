using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using AttendanceSystem.Application.Common.Network;

namespace AttendanceSystem.Infrastructure.Network;

/// <summary>
/// Parses neighbor/ARP command output (Linux <c>ip -4 neigh</c>, macOS/Windows <c>arp -a</c>)
/// into typed entries. Pure and unit-testable with fixtures; never executes commands.
/// </summary>
public static partial class NeighborTableParser
{
    [GeneratedRegex(@"\b(?:\d{1,3}\.){3}\d{1,3}\b")]
    private static partial Regex IpRegex();

    [GeneratedRegex(@"(?:[0-9a-fA-F]{1,2}[:-]){5}[0-9a-fA-F]{1,2}")]
    private static partial Regex MacRegex();

    private static readonly HashSet<string> KnownStates = new(StringComparer.OrdinalIgnoreCase)
    {
        "REACHABLE", "STALE", "DELAY", "PROBE", "PERMANENT", "dynamic", "static", "FAILED", "INCOMPLETE"
    };

    public static IReadOnlyList<NeighborEntry> Parse(string output, string evidenceSource)
    {
        var entries = new List<NeighborEntry>();
        if (string.IsNullOrWhiteSpace(output)) return entries;

        foreach (var line in output.Split('\n'))
        {
            var entry = ParseLine(line.Trim(), evidenceSource);
            if (entry is not null) entries.Add(entry);
        }
        return entries;
    }

    public static NeighborEntry? ParseLine(string line, string evidenceSource)
    {
        if (string.IsNullOrWhiteSpace(line)) return null;
        // Windows "arp -a" section header ("Interface: 192.168.1.100 --- 0x4") is not a neighbor entry.
        if (line.StartsWith("Interface:", StringComparison.OrdinalIgnoreCase)) return null;

        var ipMatch = IpRegex().Match(line);
        if (!ipMatch.Success) return null;
        if (!IPAddress.TryParse(ipMatch.Value, out var address) || address.AddressFamily != AddressFamily.InterNetwork) return null;

        var macMatch = MacRegex().Match(line);
        return new NeighborEntry(
            address,
            macMatch.Success ? NormalizeMac(macMatch.Value) : null,
            ExtractInterface(line),
            ExtractState(line),
            evidenceSource);
    }

    private static string ExtractState(string line)
    {
        foreach (var state in KnownStates)
            if (line.Contains(state, StringComparison.OrdinalIgnoreCase))
                return state.ToLowerInvariant();
        return "unknown";
    }

    private static string? ExtractInterface(string line)
    {
        // Linux "ip -4 neigh show": "... dev enp3s0 lladdr ..."
        var dev = Regex.Match(line, @"\bdev\s+(\S+)", RegexOptions.IgnoreCase);
        if (dev.Success) return dev.Groups[1].Value;

        // macOS "arp -a": "... on en0 ifscope ..."
        var on = Regex.Match(line, @"\bon\s+(\S+)", RegexOptions.IgnoreCase);
        if (on.Success) return on.Groups[1].Value;

        return null;
    }

    private static string NormalizeMac(string mac)
    {
        var octets = mac.Split(':', '-')
            .Select(octet => octet.Length == 1 ? "0" + octet.ToLowerInvariant() : octet.ToLowerInvariant());
        return string.Join(":", octets);
    }
}
