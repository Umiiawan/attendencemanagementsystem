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
        if (!interfaceInfo.IsActive || !interfaceInfo.IsEthernet || interfaceInfo.IsWifi ||
            interfaceInfo.SourceFor(deviceAddress) is not null ||
            !SubnetCalculator.IsPrivateOrLinkLocal(deviceAddress) || IPAddress.IsLoopback(deviceAddress) ||
            devicePrefixLength is < 1 or > 30) return null;

        var excluded = otherInterfaceAddresses.Concat(interfaceInfo.IPv4Addresses)
            .Concat(interfaceInfo.Gateways).Distinct().ToArray();
        var candidate = SubnetCalculator.RecommendSecondaryIP(deviceAddress, devicePrefixLength, excluded);
        if (candidate is not null)
            return new IpRecommendation(candidate, devicePrefixLength,
                $"Potential secondary address on {interfaceInfo.Name}; confirm routing and address availability first.",
                conflictChecked: false, warning: "Address availability is not verified. Consult your network administrator before applying.");

        return null;
    }

}
