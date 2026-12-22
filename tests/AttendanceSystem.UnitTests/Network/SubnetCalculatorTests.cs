using System.Net;
using AttendanceSystem.Application.Common.Network;
using Xunit;

namespace AttendanceSystem.UnitTests.Network;

public class SubnetCalculatorTests
{
    [Fact]
    public void NetworkAddress_CalculatesCorrectNetwork()
    {
        var ip = IPAddress.Parse("192.168.1.100");
        var network = SubnetCalculator.NetworkAddress(ip, 24);
        Assert.Equal("192.168.1.0", network.ToString());
    }

    [Fact]
    public void NetworkAddress_HandlesNon_24_Prefix()
    {
        var ip = IPAddress.Parse("10.0.0.50");
        var network = SubnetCalculator.NetworkAddress(ip, 20);
        Assert.Equal("10.0.0.0", network.ToString());
    }

    [Fact]
    public void BroadcastAddress_CalculatesCorrectBroadcast()
    {
        var ip = IPAddress.Parse("192.168.1.100");
        var broadcast = SubnetCalculator.BroadcastAddress(ip, 24);
        Assert.Equal("192.168.1.255", broadcast.ToString());
    }

    [Fact]
    public void AreOnSameSubnet_DetectsDifferentSubnets()
    {
        var computer = IPAddress.Parse("192.168.1.100");
        var device = IPAddress.Parse("192.168.2.201");
        Assert.False(SubnetCalculator.AreOnSameSubnet(computer, 24, device, 24));
    }

    [Fact]
    public void AreOnSameSubnet_SameSubnet_ReturnsTrue()
    {
        var computer = IPAddress.Parse("192.168.1.100");
        var device = IPAddress.Parse("192.168.1.201");
        Assert.True(SubnetCalculator.AreOnSameSubnet(computer, 24, device, 24));
    }

    [Fact]
    public void IsLinkLocal_Detects169254()
    {
        var ip = IPAddress.Parse("169.254.1.1");
        Assert.True(SubnetCalculator.IsLinkLocal(ip));
    }

    [Fact]
    public void IsLinkLocal_RejectsNonLinkLocal()
    {
        var ip = IPAddress.Parse("192.168.1.1");
        Assert.False(SubnetCalculator.IsLinkLocal(ip));
    }

    [Fact]
    public void IsPrivateOrLinkLocal_AcceptsPublic()
    {
        var ip = IPAddress.Parse("8.8.8.8");
        Assert.False(SubnetCalculator.IsPrivateOrLinkLocal(ip));
    }

    [Fact]
    public void RecommendSecondaryIP_UsesDeviceSubnet()
    {
        var device = IPAddress.Parse("192.168.2.201");
        var existing = new[] { IPAddress.Parse("192.168.1.100") };
        var recommendation = SubnetCalculator.RecommendSecondaryIP(device, 24, existing);
        Assert.NotNull(recommendation);
        Assert.Equal("192.168.2.100", recommendation!.ToString());
    }

    [Fact]
    public void RecommendSecondaryIP_RejectsPublicAddress()
    {
        var device = IPAddress.Parse("8.8.8.8");
        var recommendation = SubnetCalculator.RecommendSecondaryIP(device, 24, new[] { IPAddress.Parse("192.168.1.100") });
        Assert.Null(recommendation);
    }

    [Fact]
    public void RecommendSecondaryIP_ExcludesNetworkAndBroadcast()
    {
        var device = IPAddress.Parse("192.168.5.50");
        var recommendation = SubnetCalculator.RecommendSecondaryIP(device, 24, new[] { IPAddress.Parse("192.168.1.100") });
        Assert.NotNull(recommendation);
        var bytes = recommendation!.GetAddressBytes();
        // Should not be .0 or .255
        Assert.True(bytes[3] > 0 && bytes[3] < 255);
    }
}
