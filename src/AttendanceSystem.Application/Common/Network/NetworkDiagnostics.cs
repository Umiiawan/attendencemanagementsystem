using System.Net;

namespace AttendanceSystem.Application.Common.Network;

public enum NetworkDiagnosticStatus
{
    LinkAvailable,
    NoLink,
    NoIP,
    LinkLocalOnly,
    DifferentSubnet,
    PotentialConflict,
    Unreachable,
    OK
}

public record NetworkDiagnosticResult
{
    public NetworkDiagnosticStatus Status { get; }
    public string? Message { get; }
    public string? TechnicalDetails { get; }

    public NetworkDiagnosticResult(NetworkDiagnosticStatus status, string? message = null, string? technicalDetails = null)
    {
        Status = status;
        Message = message;
        TechnicalDetails = technicalDetails;
    }
}

public static class NetworkDiagnostics
{
    public static NetworkDiagnosticResult DiagnoseDirectEthernet(
        NetworkInterfaceInfo interfaceInfo,
        IPAddress? deviceAddress,
        int devicePrefixLength)
    {
        if (!interfaceInfo.IsActive)
            return new NetworkDiagnosticResult(NetworkDiagnosticStatus.NoLink,
                "Ethernet cable is not connected or the adapter is disabled.",
                "Interface operational status is not UP.");

        if (interfaceInfo.IPv4Addresses.Count == 0)
            return new NetworkDiagnosticResult(NetworkDiagnosticStatus.NoIP,
                "Your Ethernet cable is connected, but your computer does not have a network address yet.",
                "No IPv4 address assigned to the interface. DHCP may be unavailable.");

        if (interfaceInfo.IPv4Addresses.All(SubnetCalculator.IsLinkLocal) &&
            (deviceAddress is null || interfaceInfo.SourceFor(deviceAddress) is null))
            return new NetworkDiagnosticResult(NetworkDiagnosticStatus.LinkLocalOnly,
                "The interface has only link-local IPv4 addresses.");

        if (deviceAddress != null && !interfaceInfo.LocalSubnets.Any(pair =>
                SubnetCalculator.AreOnSameSubnet(pair.Address, pair.Prefix, deviceAddress, devicePrefixLength)))
            return new NetworkDiagnosticResult(NetworkDiagnosticStatus.DifferentSubnet,
                "No configured interface address matches the device subnet. Confirm the device mask and routing.");
        return new NetworkDiagnosticResult(NetworkDiagnosticStatus.OK, "Network configuration appears compatible.");
    }

    public static NetworkDiagnosticResult DiagnoseSameNetwork(
        NetworkInterfaceInfo interfaceInfo,
        IPAddress? deviceAddress)
    {
        if (!interfaceInfo.IsActive)
            return new NetworkDiagnosticResult(NetworkDiagnosticStatus.NoLink,
                "The network interface is not active.",
                "Operational status is not UP.");

        if (interfaceInfo.IPv4Addresses.Count == 0)
            return new NetworkDiagnosticResult(NetworkDiagnosticStatus.NoIP,
                "No IP address is assigned to this interface.",
                "Check DHCP or static configuration.");

        if (!interfaceInfo.CanDiscover)
            return new NetworkDiagnosticResult(NetworkDiagnosticStatus.NoIP, "No usable private IPv4 subnet on this interface.");

        if (deviceAddress == null)
            return new NetworkDiagnosticResult(NetworkDiagnosticStatus.OK,
                "Interface has a valid address. No device address available for subnet check.");

        if (interfaceInfo.SourceFor(deviceAddress) is not null)
            return new NetworkDiagnosticResult(NetworkDiagnosticStatus.OK, "Computer and device appear to be on the same network.");

        return new NetworkDiagnosticResult(NetworkDiagnosticStatus.DifferentSubnet,
            "The device is outside this interface's configured IPv4 subnets. Check other interfaces or routing before changing addresses.",
            $"Device: {deviceAddress}");
    }
}
