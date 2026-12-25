using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace AttendanceSystem.Application.Common.Network;

public class NetworkInterfaceInfo
{
    public string Id { get; }
    public string Name { get; }
    public string Description { get; }
    public OperationalStatus Status { get; }
    public bool IsEthernet { get; }
    public bool IsWifi { get; }
    public bool IsActive { get; }
    public List<IPAddress> IPv4Addresses { get; } = new();
    public List<string> IPv4SubnetMasks { get; } = new();
    public List<int> IPv4PrefixLengths { get; } = new();
    public List<IPAddress> Gateways { get; } = new();

    public NetworkInterfaceInfo(NetworkInterface adapter)
    {
        Id = adapter.Id;
        Name = adapter.Name;
        Description = adapter.Description;
        Status = adapter.OperationalStatus;
        IsEthernet = adapter.NetworkInterfaceType == NetworkInterfaceType.Ethernet;
        IsWifi = adapter.NetworkInterfaceType == NetworkInterfaceType.Wireless80211;
        IsActive = Status == OperationalStatus.Up;

        foreach (var unicast in adapter.GetIPProperties().UnicastAddresses)
        {
            if (unicast.Address.AddressFamily != AddressFamily.InterNetwork)
                continue;

            // IPv4Mask is the OS-reported netmask; do not infer a /24 or broaden a missing prefix.
            int prefix;
            try { prefix = PrefixFromMask(unicast.IPv4Mask); }
            catch (PlatformNotSupportedException) { prefix = unicast.PrefixLength; }
            if (prefix is <= 0 or > 32) continue;
            IPv4Addresses.Add(unicast.Address);
            IPv4PrefixLengths.Add(prefix);
            var maskBytes = new byte[4];
            for (int i = 0; i < 4; i++)
            {
                var bits = Math.Min(prefix - i * 8, 8);
                if (bits > 0) maskBytes[i] = (byte)(0xFF << (8 - bits) & 0xFF);
            }
            IPv4SubnetMasks.Add(new IPAddress(maskBytes).ToString());
        }

        foreach (var gateway in adapter.GetIPProperties().GatewayAddresses)
        {
            if (gateway.Address.AddressFamily == AddressFamily.InterNetwork)
                Gateways.Add(gateway.Address);
        }
    }

    public static int PrefixFromMask(IPAddress? mask)
    {
        if (mask?.AddressFamily != AddressFamily.InterNetwork) return -1;
        int prefix = 0;
        bool zeroSeen = false;
        foreach (var octet in mask.GetAddressBytes())
            for (int bit = 7; bit >= 0; bit--)
                if ((octet & (1 << bit)) == 0) zeroSeen = true;
                else if (zeroSeen) return -1;
                else prefix++;
        return prefix;
    }

    public IEnumerable<(IPAddress Address, int Prefix)> LocalSubnets =>
        IPv4Addresses.Zip(IPv4PrefixLengths)
            .Where(pair => IsActive && pair.Second is > 0 and <= 32 &&
                pair.First.AddressFamily == AddressFamily.InterNetwork &&
                SubnetCalculator.IsPrivateOrLinkLocal(pair.First) && !IPAddress.IsLoopback(pair.First))
            .Select(pair => (pair.First, pair.Second));

    public IPAddress? SourceFor(IPAddress destination) =>
        !SubnetCalculator.IsPrivateOrLinkLocal(destination) || IPAddress.IsLoopback(destination)
            ? null : LocalSubnets.Where(pair => SubnetCalculator.Contains(pair.Address, pair.Prefix, destination))
            .OrderByDescending(pair => pair.Prefix).Select(pair => pair.Address).FirstOrDefault();

    public bool CanDiscover => LocalSubnets.Any();

    // Test-friendly constructor — use only in unit tests
    public NetworkInterfaceInfo(string id, string name, OperationalStatus status,
        IPAddress? ipv4, int prefixLength, bool isEthernet, bool isWifi)
    {
        Id = id;
        Name = name;
        Description = name;
        Status = status;
        IsEthernet = isEthernet;
        IsWifi = isWifi;
        IsActive = status == OperationalStatus.Up;
        if (ipv4 is not null)
        {
            IPv4Addresses.Add(ipv4);
            IPv4PrefixLengths.Add(prefixLength);
        }
    }
}
