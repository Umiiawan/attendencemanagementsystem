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

        if (interfaceInfo.IPv4Addresses.Count == 1 && SubnetCalculator.IsLinkLocal(interfaceInfo.IPv4Addresses[0]))
            return new NetworkDiagnosticResult(NetworkDiagnosticStatus.LinkLocalOnly,
                "Your computer received a temporary network address (link-local). The biometric device likely has a proper network address.",
                $"Interface has link-local address {interfaceInfo.IPv4Addresses[0]}. DHCP unavailable.");

        if (deviceAddress != null)
        {
            var computerPrefix = interfaceInfo.IPv4PrefixLengths.FirstOrDefault();
            if (!SubnetCalculator.AreOnSameSubnet(interfaceInfo.IPv4Addresses[0], computerPrefix, deviceAddress, devicePrefixLength))
            {
                var recommendation = SubnetCalculator.RecommendSecondaryIP(
                    deviceAddress, devicePrefixLength, interfaceInfo.IPv4Addresses);
                
                return new NetworkDiagnosticResult(NetworkDiagnosticStatus.DifferentSubnet,
                    $"Your computer ({interfaceInfo.IPv4Addresses[0]}) and the device ({deviceAddress}) are on different networks.",
                    $"Computer prefix: /{computerPrefix}, device prefix: /{devicePrefixLength}. " +
                    (recommendation != null ? $"Recommended secondary IP: {recommendation}/{devicePrefixLength}." : "No safe recommendation available."));
            }
        }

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

        if (deviceAddress == null)
            return new NetworkDiagnosticResult(NetworkDiagnosticStatus.OK,
                "Interface has a valid address. No device address available for subnet check.");

        var computerPrefix = interfaceInfo.IPv4PrefixLengths.Count > 0 ? interfaceInfo.IPv4PrefixLengths[0] : 24;
        var deviceSubnet = SubnetCalculator.NetworkAddress(deviceAddress, 24);
        var computerSubnet = SubnetCalculator.NetworkAddress(interfaceInfo.IPv4Addresses[0], computerPrefix);

        if (deviceSubnet.Equals(computerSubnet))
            return new NetworkDiagnosticResult(NetworkDiagnosticStatus.OK, "Computer and device appear to be on the same network.");

        return new NetworkDiagnosticResult(NetworkDiagnosticStatus.DifferentSubnet,
            "Computer and device are on different subnets.",
            $"Computer: {interfaceInfo.IPv4Addresses[0]}/{computerPrefix}, Device: {deviceAddress}");
    }
}
