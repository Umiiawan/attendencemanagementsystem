using System;
using System.Collections.Generic;
using System.Linq;

namespace AttendanceSystem.Application.DeviceFingerprinting;

public sealed record DeviceIdentityEvidence(
    string? Protocol,
    string? ManufacturerNamespace,
    string? SerialNumber,
    string? MacAddress,
    string? InterfaceId,
    IReadOnlyList<string> Addresses);

public enum IdentityMatchKind
{
    Exact,
    Strong,
    Weak,
    Ambiguous,
    Conflict,
    NoMatch
}

public sealed record IdentityMatch(IdentityMatchKind Kind, string Reason);

/// <summary>
/// Stable device identity foundation. A device is never identified by IP address alone. Serial
/// numbers are scoped to a manufacturer namespace (they are not assumed globally unique). MAC and
/// interface identity are supporting evidence. This type never mutates registered device addresses.
/// </summary>
public static class StableDeviceIdentity
{
    /// <summary>Deterministic identity key only when verified serial + manufacturer namespace exist.</summary>
    public static string? BuildKey(DeviceIdentityEvidence evidence)
    {
        var serial = Normalize(evidence.SerialNumber);
        var ns = Normalize(evidence.ManufacturerNamespace);
        if (serial is null || ns is null) return null;
        return $"{ns}:{serial}";
    }

    public static IdentityMatch Match(DeviceIdentityEvidence left, DeviceIdentityEvidence right)
    {
        var leftSerial = Normalize(left.SerialNumber);
        var rightSerial = Normalize(right.SerialNumber);
        var leftNamespace = Normalize(left.ManufacturerNamespace);
        var rightNamespace = Normalize(right.ManufacturerNamespace);
        var leftProtocol = Normalize(left.Protocol);
        var rightProtocol = Normalize(right.Protocol);

        if (leftSerial is not null && rightSerial is not null)
        {
            if (leftSerial == rightSerial)
            {
                if (leftNamespace is not null && rightNamespace is not null && leftNamespace != rightNamespace)
                    return new IdentityMatch(IdentityMatchKind.Conflict,
                        "Same serial in different manufacturer namespaces; not merged.");
                if (leftProtocol is not null && rightProtocol is not null && leftProtocol != rightProtocol)
                    return new IdentityMatch(IdentityMatchKind.Conflict,
                        "Same serial but different communication protocol; ambiguous identity.");
                if (leftNamespace is not null && rightNamespace is not null)
                    return new IdentityMatch(IdentityMatchKind.Exact, "Verified serial and manufacturer namespace match.");
                return new IdentityMatch(IdentityMatchKind.Strong, "Verified serial matches; namespace not fully confirmed.");
            }
            return new IdentityMatch(IdentityMatchKind.NoMatch, "Different verified serial numbers.");
        }

        var leftMac = NormalizeMac(left.MacAddress);
        var rightMac = NormalizeMac(right.MacAddress);
        if (leftMac is not null && rightMac is not null)
        {
            if (leftMac != rightMac)
                return new IdentityMatch(IdentityMatchKind.NoMatch, "Different MAC addresses.");
            var leftInterface = Normalize(left.InterfaceId);
            var rightInterface = Normalize(right.InterfaceId);
            if (leftInterface is not null && leftInterface == rightInterface)
                return new IdentityMatch(IdentityMatchKind.Strong, "MAC and interface match; serial not verified.");
            return new IdentityMatch(IdentityMatchKind.Ambiguous,
                "MAC matches but interface differs; do not merge automatically.");
        }

        var overlap = left.Addresses.Intersect(right.Addresses, StringComparer.OrdinalIgnoreCase).Any();
        return overlap
            ? new IdentityMatch(IdentityMatchKind.Weak, "Only a network address overlaps; never sufficient to merge devices.")
            : new IdentityMatch(IdentityMatchKind.NoMatch, "No shared identity evidence.");
    }

    private static string? Normalize(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim().ToLowerInvariant();

    private static string? NormalizeMac(string? mac)
    {
        if (string.IsNullOrWhiteSpace(mac)) return null;
        var hex = new System.Text.StringBuilder(12);
        foreach (var character in mac)
            if (Uri.IsHexDigit(character)) hex.Append(char.ToLowerInvariant(character));
        return hex.Length == 12 ? hex.ToString() : null;
    }
}
