using AttendanceSystem.Application.DeviceFingerprinting;
using Xunit;

namespace AttendanceSystem.UnitTests.DeviceFingerprinting;

public class StableDeviceIdentityTests
{
    private static DeviceIdentityEvidence Evidence(
        string? serial = "SN-1",
        string? ns = "zkteco",
        string? protocol = "zkteco",
        string? mac = "00:11:22:33:44:55",
        string? iface = "eth0",
        params string[] addresses) =>
        new(protocol, ns, serial, mac, iface, addresses.Length == 0 ? new[] { "192.168.1.5" } : addresses);

    [Fact]
    public void BuildKey_RequiresVerifiedSerialAndNamespace()
    {
        Assert.Null(StableDeviceIdentity.BuildKey(Evidence(serial: null)));
        Assert.Null(StableDeviceIdentity.BuildKey(Evidence(ns: null)));
        Assert.Equal("zkteco:sn-1", StableDeviceIdentity.BuildKey(Evidence()));
        Assert.NotEqual(
            StableDeviceIdentity.BuildKey(Evidence(ns: "zkteco")),
            StableDeviceIdentity.BuildKey(Evidence(ns: "hikvision")));
    }

    [Fact]
    public void Match_SameSerialAndNamespace_IsExact()
    {
        var result = StableDeviceIdentity.Match(Evidence(), Evidence());
        Assert.Equal(IdentityMatchKind.Exact, result.Kind);
    }

    [Fact]
    public void Match_SameSerialDifferentNamespace_IsConflict()
    {
        var result = StableDeviceIdentity.Match(Evidence(ns: "zkteco"), Evidence(ns: "hikvision"));
        Assert.Equal(IdentityMatchKind.Conflict, result.Kind);
    }

    [Fact]
    public void Match_SameSerialDifferentProtocol_IsConflict()
    {
        var result = StableDeviceIdentity.Match(Evidence(protocol: "zkteco"), Evidence(protocol: "hikvision-isapi"));
        Assert.Equal(IdentityMatchKind.Conflict, result.Kind);
    }

    [Fact]
    public void Match_DifferentSerials_IsNoMatch()
    {
        var result = StableDeviceIdentity.Match(Evidence(serial: "SN-1"), Evidence(serial: "SN-2"));
        Assert.Equal(IdentityMatchKind.NoMatch, result.Kind);
    }

    [Fact]
    public void Match_SameMacAndInterface_IsStrong()
    {
        var result = StableDeviceIdentity.Match(Evidence(serial: null), Evidence(serial: null));
        Assert.Equal(IdentityMatchKind.Strong, result.Kind);
    }

    [Fact]
    public void Match_SameMacDifferentInterface_IsAmbiguous()
    {
        var result = StableDeviceIdentity.Match(Evidence(serial: null, iface: "eth0"), Evidence(serial: null, iface: "eth1"));
        Assert.Equal(IdentityMatchKind.Ambiguous, result.Kind);
    }

    [Fact]
    public void Match_OnlyAddressOverlap_IsWeakAndNeverMerges()
    {
        var left = new DeviceIdentityEvidence("zkteco", "zkteco", null, null, "eth0", new[] { "192.168.1.5" });
        var right = new DeviceIdentityEvidence("hk", "hikvision", null, null, "eth1", new[] { "192.168.1.5" });

        var result = StableDeviceIdentity.Match(left, right);

        Assert.Equal(IdentityMatchKind.Weak, result.Kind);
        Assert.Null(StableDeviceIdentity.BuildKey(left));
    }

    [Fact]
    public void Match_NoSharedEvidence_IsNoMatch()
    {
        var left = new DeviceIdentityEvidence("zkteco", "zkteco", null, null, "eth0", new[] { "192.168.1.5" });
        var right = new DeviceIdentityEvidence("hk", "hikvision", null, null, "eth1", new[] { "192.168.1.9" });

        Assert.Equal(IdentityMatchKind.NoMatch, StableDeviceIdentity.Match(left, right).Kind);
    }
}
