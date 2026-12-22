using System.Net;
using System.Net.Sockets;

namespace AttendanceSystem.Application.Common.Network;

public record IpRecommendation
{
    public IPAddress Address { get; }
    public int PrefixLength { get; }
    public string Reason { get; }
    public bool ConflictChecked { get; }
    public string? Warning { get; }

    public IpRecommendation(IPAddress address, int prefixLength, string reason, bool conflictChecked, string? warning = null)
    {
        Address = address;
        PrefixLength = prefixLength;
        Reason = reason;
        ConflictChecked = conflictChecked;
        Warning = warning;
    }
}

public static class IpRecommendationEngine
{
    /// <summary>
    /// Recommend a secondary IP address for the computer to reach a device
    /// on a different subnet. The existing Wi-Fi or primary interface is
    /// not modified — only a secondary address is suggested on the
    /// selected Ethernet interface.
    /// </summary>
    public static IpRecommendation? Recommend(
        NetworkInterfaceInfo interfaceInfo,
        IPAddress deviceAddress,
        int devicePrefixLength,
        IReadOnlyCollection<IPAddress> otherInterfaceAddresses)
    {
        if (!SubnetCalculator.IsPrivateOrLinkLocal(deviceAddress))
            return null; // Never recommend public addresses

        var network = SubnetCalculator.NetworkAddress(deviceAddress, devicePrefixLength);
        var broadcast = SubnetCalculator.BroadcastAddress(deviceAddress, devicePrefixLength);

        // Build exclusion set: device address, network, broadcast,
        // all existing computer addresses, and addresses on other interfaces
        var excluded = new HashSet<IPAddress>(otherInterfaceAddresses, EqualityComparer<IPAddress>.Default);
        excluded.Add(interfaceInfo.IPv4Addresses.Count > 0 ? interfaceInfo.IPv4Addresses[0] : IPAddress.Any);
        excluded.Add(deviceAddress);
        excluded.Add(network);
        excluded.Add(broadcast);

        var candidates = new[]
        {
            TryHost(deviceAddress, devicePrefixLength, 100),
            TryHost(deviceAddress, devicePrefixLength, 1),
            TryHost(deviceAddress, devicePrefixLength, 2),
            TryHost(deviceAddress, devicePrefixLength, 10),
            TryHost(deviceAddress, devicePrefixLength, 100),
        }.Where(c => c is not null).Select(c => c!).Distinct().ToArray();

        foreach (var candidate in candidates)
        {
            if (excluded.Contains(candidate))
                continue;

            // A failed ping does NOT prove an address is unused —
            // mark conflictChecked = false and warn the user.
            return new IpRecommendation(
                candidate,
                devicePrefixLength,
                $"Adds a secondary address {candidate}/{devicePrefixLength} to {interfaceInfo.Name} so it can reach the device at {deviceAddress}.",
                conflictChecked: false,
                warning: "A failed ping does not prove this address is unused on your network. Verify it is free before applying.");
        }

        return null;
    }

    private static IPAddress? TryHost(IPAddress deviceAddress, int prefixLength, int host)
    {
        if (prefixLength >= 31) return null;
        var hostBits = 32 - prefixLength;
        if (host < 1 || host >= (1 << hostBits)) return null;

        var network = SubnetCalculator.NetworkAddress(deviceAddress, prefixLength);
        var bytes = network.GetAddressBytes();
        var candidate = new byte[4];
        Array.Copy(bytes, 0, candidate, 0, prefixLength / 8);

        if (prefixLength % 8 > 0)
        {
            var networkByte = bytes[prefixLength / 8];
            var hostByte = (byte)(host & 0xFF);
            candidate[prefixLength / 8] = (byte)(networkByte | hostByte);
            for (int i = prefixLength / 8 + 1; i < 4; i++)
            {
                var shift = i * 8 - prefixLength;
                candidate[i] = (byte)((host >> Math.Max(0, shift - 8)) & 0xFF);
            }
        }
        else
        {
            for (int i = prefixLength / 8; i < 4; i++)
            {
                var shift = i * 8 - prefixLength;
                candidate[i] = (byte)((host >> Math.Max(0, shift - 8)) & 0xFF);
            }
        }

        var result = new IPAddress(candidate);
        if (result.Equals(network) || !SubnetCalculator.IsPrivateOrLinkLocal(result))
            return null;
        return result;
    }
}
