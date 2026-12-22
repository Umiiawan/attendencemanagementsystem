using System.Net;
using System.Net.NetworkInformation;
using AttendanceSystem.Application.Common.Network;
using Xunit;

namespace AttendanceSystem.UnitTests.Network;

public class NetworkDiagnosticsTests
{
    private static NetworkInterfaceInfo MakeInterface(
        string ipv4 = "192.168.1.100",
        int prefix = 24,
        OperationalStatus status = OperationalStatus.Up,
        string id = "eth0",
        string name = "Ethernet",
        bool isEthernet = true,
        bool isWifi = false)
    {
        return new NetworkInterfaceInfo(
            id, name, status,
            ipv4 != null ? IPAddress.Parse(ipv4) : null,
            prefix, isEthernet, isWifi);
    }

    [Fact]
    public void DiagnoseDirectEthernet_NoLink_ReturnsNoLink()
    {
        var info = MakeInterface(status: OperationalStatus.Down);
        var result = NetworkDiagnostics.DiagnoseDirectEthernet(info, null, 24);
        Assert.Equal(NetworkDiagnosticStatus.NoLink, result.Status);
    }

    [Fact]
    public void DiagnoseDirectEthernet_NoIP_ReturnsNoIP()
    {
        var info = MakeInterface(ipv4: null);
        var result = NetworkDiagnostics.DiagnoseDirectEthernet(info, null, 24);
        Assert.Equal(NetworkDiagnosticStatus.NoIP, result.Status);
    }

    [Fact]
    public void DiagnoseDirectEthernet_LinkLocal_ReturnsLinkLocalOnly()
    {
        var info = MakeInterface(ipv4: "169.254.1.1");
        var result = NetworkDiagnostics.DiagnoseDirectEthernet(info, null, 24);
        Assert.Equal(NetworkDiagnosticStatus.LinkLocalOnly, result.Status);
    }

    [Fact]
    public void DiagnoseDirectEthernet_DifferentSubnet_ReturnsDifferentSubnet()
    {
        var info = MakeInterface(ipv4: "192.168.1.100");
        var deviceAddr = IPAddress.Parse("192.168.2.201");
        var result = NetworkDiagnostics.DiagnoseDirectEthernet(info, deviceAddr, 24);
        Assert.Equal(NetworkDiagnosticStatus.DifferentSubnet, result.Status);
    }

    [Fact]
    public void DiagnoseDirectEthernet_SameSubnet_ReturnsOK()
    {
        var info = MakeInterface(ipv4: "192.168.1.100");
        var deviceAddr = IPAddress.Parse("192.168.1.201");
        var result = NetworkDiagnostics.DiagnoseDirectEthernet(info, deviceAddr, 24);
        Assert.Equal(NetworkDiagnosticStatus.OK, result.Status);
    }

    [Fact]
    public void IpRecommendation_RecommendsSecondaryAddress()
    {
        var interfaceInfo = MakeInterface(ipv4: "192.168.1.100");
        var deviceAddr = IPAddress.Parse("192.168.2.201");

        var recommendation = IpRecommendationEngine.Recommend(
            interfaceInfo, deviceAddr, 24, new List<IPAddress>());

        Assert.NotNull(recommendation);
        Assert.Equal("192.168.2.100", recommendation!.Address.ToString());
        Assert.False(recommendation.ConflictChecked);
        Assert.NotNull(recommendation.Warning);
    }

    [Fact]
    public void IpRecommendation_RejectsPublicAddress()
    {
        var interfaceInfo = MakeInterface(ipv4: "192.168.1.100");
        var publicAddr = IPAddress.Parse("8.8.8.8");

        var recommendation = IpRecommendationEngine.Recommend(
            interfaceInfo, publicAddr, 24, new List<IPAddress>());

        Assert.Null(recommendation);
    }

    [Fact]
    public void IpRecommendation_ExcludesExistingComputerAddresses()
    {
        var interfaceInfo = MakeInterface(ipv4: "192.168.2.100");
        var deviceAddr = IPAddress.Parse("192.168.2.201");

        var recommendation = IpRecommendationEngine.Recommend(
            interfaceInfo, deviceAddr, 24,
            new List<IPAddress> { IPAddress.Parse("192.168.2.100") });

        Assert.NotNull(recommendation);
        Assert.NotEqual("192.168.2.100", recommendation!.Address.ToString());
    }
}
