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

            IPv4Addresses.Add(unicast.Address);
            IPv4PrefixLengths.Add(unicast.PrefixLength);
            var maskBytes = new byte[4];
            for (int i = 0; i < 4; i++)
            {
                var bits = Math.Min(unicast.PrefixLength - i * 8, 8);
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
