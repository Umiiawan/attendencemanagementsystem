using System.Net;
using System.Net.Sockets;

namespace AttendanceSystem.Application.Common.Network;

public static class SubnetCalculator
{
    /// <summary>
    /// Calculate the network address from an IP and prefix length.
    /// </summary>
    public static IPAddress NetworkAddress(IPAddress ip, int prefixLength)
    {
        var bytes = ip.GetAddressBytes();
        var network = new byte[4];
        
        // Copy whole octets
        var fullOctets = prefixLength / 8;
        Array.Copy(bytes, 0, network, 0, fullOctets);
        
        // Handle partial octet
        if (prefixLength % 8 > 0)
        {
            var remainingBits = prefixLength % 8;
            var mask = (byte)(0xFF << (8 - remainingBits) & 0xFF);
            network[fullOctets] = (byte)(bytes[fullOctets] & mask);
        }
        
        return new IPAddress(network);
    }

    /// <summary>
    /// Calculate the broadcast address from an IP and prefix length.
    /// For /31 and /32, broadcast equals network (no broadcast range).
    /// </summary>
    public static IPAddress BroadcastAddress(IPAddress ip, int prefixLength)
    {
        if (prefixLength >= 31)
            return NetworkAddress(ip, prefixLength);
        
        var bytes = ip.GetAddressBytes();
        var broadcast = new byte[4];
        
        var fullOctets = prefixLength / 8;
        Array.Copy(bytes, 0, broadcast, 0, fullOctets);
        
        if (prefixLength % 8 > 0)
        {
            var remainingBits = prefixLength % 8;
            var mask = (byte)(0xFF << (8 - remainingBits) & 0xFF);
            broadcast[fullOctets] = (byte)((bytes[fullOctets] & mask) | (0xFF & ~mask));
        }
        else
        {
            // Remaining octets are all hosts
            for (int i = fullOctets; i < 4; i++)
                broadcast[i] = 0xFF;
        }
        
        return new IPAddress(broadcast);
    }

    /// <summary>
    /// Check if two addresses are on the same subnet.
    /// </summary>
    public static bool AreOnSameSubnet(IPAddress a, int prefixA, IPAddress b, int prefixB)
    {
        // If prefixes differ, we need to check both ways
        var networkA = NetworkAddress(a, prefixA);
        var networkB = NetworkAddress(b, prefixB);
        
        // They're on the same subnet if both addresses fall within the other's subnet
        // For a definitive answer with different prefixes, check both directions
        return Contains(networkA, prefixA, b) && Contains(networkB, prefixB, a)
            || Contains(networkA, prefixA, b) && Contains(networkB, prefixB, a);
    }

    /// <summary>
    /// Check if a specific address falls within a given network/prefix.
    /// </summary>
    public static bool Contains(IPAddress network, int prefixLength, IPAddress address)
    {
        if (network.AddressFamily != address.AddressFamily)
            return false;
        
        var netBytes = network.GetAddressBytes();
        var addrBytes = address.GetAddressBytes();
        
        // Mask and compare
        var mask = PrefixToMask(prefixLength);
        for (int i = 0; i < 4; i++)
        {
            if ((netBytes[i] & mask[i]) != (addrBytes[i] & mask[i]))
                return false;
        }
        return true;
    }

    /// <summary>
    /// Get recommended secondary IP for reaching a device on a different subnet.
    /// The recommendation is based on the device's subnet.
    /// </summary>
    public static IPAddress? RecommendSecondaryIP(
        IPAddress deviceAddress,
        int devicePrefixLength,
        IReadOnlyCollection<IPAddress> existingComputerAddresses,
        IPAddress? preferredHost = null)
    {
        var network = NetworkAddress(deviceAddress, devicePrefixLength);
        var broadcast = BroadcastAddress(deviceAddress, devicePrefixLength);
        
        if (devicePrefixLength >= 31)
            return null; // No usable host range
        
        // Try preferred host first
        if (preferredHost != null && IsUsable(preferredHost, network, broadcast, devicePrefixLength, existingComputerAddresses, deviceAddress))
            return preferredHost;
        
        // Try .100 in the device's subnet
        var recommended = TryHostInSubnet(network, devicePrefixLength, 100);
        if (recommended != null && IsUsable(recommended, network, broadcast, devicePrefixLength, existingComputerAddresses, deviceAddress))
            return recommended;
        
        // Try .1
        recommended = TryHostInSubnet(network, devicePrefixLength, 1);
        if (recommended != null && IsUsable(recommended, network, broadcast, devicePrefixLength, existingComputerAddresses, deviceAddress))
            return recommended;
        
        // Scan a few hosts
        for (int host = 2; host <= 10; host++)
        {
            recommended = TryHostInSubnet(network, devicePrefixLength, host);
            if (recommended != null && IsUsable(recommended, network, broadcast, devicePrefixLength, existingComputerAddresses, deviceAddress))
                return recommended;
        }
        
        return null;
    }

    private static bool IsUsable(
        IPAddress candidate,
        IPAddress network,
        IPAddress broadcast,
        int prefixLength,
        IReadOnlyCollection<IPAddress> excluded,
        IPAddress deviceAddress)
    {
        if (prefixLength >= 31) return false;
        if (candidate.Equals(network)) return false;
        if (candidate.Equals(broadcast)) return false;
        if (candidate.Equals(deviceAddress)) return false;
        if (excluded.Contains(candidate)) return false;
        if (!IsPrivateOrLinkLocal(candidate)) return false;
        return true;
    }

    private static IPAddress? TryHostInSubnet(IPAddress network, int prefixLength, int hostOffset)
    {
        var bytes = network.GetAddressBytes();
        // Host part is the last (32 - prefixLength) bits
        var hostBits = 32 - prefixLength;
        if (hostOffset >= (1 << hostBits))
            return null; // Exceeds host range
        
        var candidate = new byte[4];
        Array.Copy(bytes, 0, candidate, 0, prefixLength / 8);
        
        if (prefixLength % 8 > 0)
        {
            var networkByte = bytes[prefixLength / 8];
            var hostByte = (byte)(hostOffset & 0xFF);
            // Merge: keep network bits, add host bits
            candidate[prefixLength / 8] = (byte)(networkByte | hostByte);
            
            // For multi-octet host parts, set remaining octets
            for (int i = prefixLength / 8 + 1; i < 4; i++)
            {
                var shift = i * 8 - prefixLength;
                candidate[i] = (byte)((hostOffset >> Math.Max(0, shift - 8)) & 0xFF);
            }
        }
        else
        {
            // Host is entirely in remaining octets
            for (int i = prefixLength / 8; i < 4; i++)
            {
                var shift = i * 8 - prefixLength;
                candidate[i] = (byte)((hostOffset >> Math.Max(0, shift - 8)) & 0xFF);
            }
        }
        
        return new IPAddress(candidate);
    }

    private static byte[] PrefixToMask(int prefixLength)
    {
        var mask = new byte[4];
        for (int i = 0; i < 4; i++)
        {
            var bits = Math.Min(prefixLength - i * 8, 8);
            if (bits > 0)
                mask[i] = (byte)(0xFF << (8 - bits) & 0xFF);
        }
        return mask;
    }

    public static bool IsPrivateOrLinkLocal(IPAddress address)
    {
        if (address.Equals(IPAddress.Loopback)) return true;
        if (IsRfc1918(address)) return true;

        var bytes = address.GetAddressBytes();
        // Link-local 169.254.0.0/16
        if (bytes.Length == 4 && bytes[0] == 169 && bytes[1] == 254) return true;

        return false;
    }

    private static bool IsRfc1918(IPAddress address)
    {
        if (address.AddressFamily != AddressFamily.InterNetwork) return false;
        var b = address.GetAddressBytes();
        // 10.0.0.0/8, 172.16.0.0/12, 192.168.0.0/16
        if (b[0] == 10) return true;
        if (b[0] == 172 && b[1] >= 16 && b[1] <= 31) return true;
        if (b[0] == 192 && b[1] == 168) return true;
        return false;
    }

    public static bool IsMulticast(IPAddress address)
    {
        if (address.AddressFamily != AddressFamily.InterNetwork) return false;
        var b = address.GetAddressBytes();
        return b[0] >= 224 && b[0] <= 239;
    }

    public static bool IsLinkLocal(IPAddress address)
    {
        var bytes = address.GetAddressBytes();
        return address.AddressFamily == AddressFamily.InterNetwork
            && bytes[0] == 169
            && bytes[1] == 254;
    }
}
