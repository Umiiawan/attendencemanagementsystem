using System.Linq;
using System.Net;
using AttendanceSystem.Infrastructure.Network;
using Xunit;

namespace AttendanceSystem.UnitTests.Network;

public class NeighborTableParserTests
{
    [Fact]
    public void Parse_LinuxIpNeigh_ExtractsAddressMacAndState()
    {
        const string output = """
            192.168.1.1 dev enp3s0 lladdr aa:bb:cc:dd:ee:ff REACHABLE
            192.168.1.2 dev enp3s0 FAILED
            10.0.0.1 dev enp4s0 lladdr 11:22:33:44:55:66 STALE
            """;

        var entries = NeighborTableParser.Parse(output, "ip-neigh");

        Assert.Equal(3, entries.Count);
        var first = entries[0];
        Assert.Equal(IPAddress.Parse("192.168.1.1"), first.Address);
        Assert.Equal("aa:bb:cc:dd:ee:ff", first.MacAddress);
        Assert.Equal("enp3s0", first.InterfaceName);
        Assert.Equal("reachable", first.State);
        Assert.Null(entries[1].MacAddress);
        Assert.Equal("failed", entries[1].State);
        Assert.Equal("stale", entries[2].State);
    }

    [Fact]
    public void Parse_MacOsArp_ExtractsAddressMacAndInterface()
    {
        const string output = """
            ? (192.168.1.1) at aa:bb:cc:dd:ee:ff on en0 ifscope [ethernet]
            ? (192.168.1.99) at 0:1:2:3:4:5 on en0 [ethernet]
            """;

        var entries = NeighborTableParser.Parse(output, "arp");

        Assert.Equal(2, entries.Count);
        Assert.Equal(IPAddress.Parse("192.168.1.1"), entries[0].Address);
        Assert.Equal("aa:bb:cc:dd:ee:ff", entries[0].MacAddress);
        Assert.Equal("en0", entries[0].InterfaceName);
        Assert.Equal("00:01:02:03:04:05", entries[1].MacAddress);
    }

    [Fact]
    public void Parse_WindowsArp_NormalizesDashMacAndSkipsHeader()
    {
        const string output = """
            Interface: 192.168.1.100 --- 0x4
              Internet Address      Physical Address      Type
              192.168.1.1           aa-bb-cc-dd-ee-ff     dynamic
              192.168.1.2           11-22-33-44-55-66     dynamic
            """;

        var entries = NeighborTableParser.Parse(output, "arp");

        Assert.Equal(2, entries.Count);
        Assert.Equal("aa:bb:cc:dd:ee:ff", entries[0].MacAddress);
        Assert.Equal("dynamic", entries[0].State);
        Assert.Equal("11:22:33:44:55:66", entries[1].MacAddress);
    }

    [Fact]
    public void Parse_MalformedAndEmpty_ReturnsNoEntries()
    {
        Assert.Empty(NeighborTableParser.Parse("", "arp"));
        Assert.Empty(NeighborTableParser.Parse("\n  \n", "arp"));
        Assert.Empty(NeighborTableParser.Parse("garbage without an ip address", "arp"));
    }

    [Fact]
    public void ParseLine_IgnoresIpv6AndPublicLikeStringsWithoutMac()
    {
        // fe80::1 is not IPv4 and must not be parsed as a neighbor candidate address.
        Assert.Null(NeighborTableParser.ParseLine("fe80::1 dev en0 lladdr aa:bb:cc:dd:ee:ff REACHABLE", "arp"));
    }
}
