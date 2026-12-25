using AttendanceSystem.Application.DTOs.Devices;
using AttendanceSystem.DAL;
using AttendanceSystem.DAL.Drivers;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using System.Net;
using System.Net.NetworkInformation;
using AttendanceSystem.Application.Common.Network;
using AttendanceSystem.Application.DeviceFingerprinting;
using AttendanceSystem.Infrastructure.DeviceFingerprinting;
using Moq;

namespace AttendanceSystem.UnitTests.Hardware;

public class H114ZktecoWireTests
{
    // Independent legacy connect vector documented by pyzk's header algorithm:
    // wire reply wraps to zero and checksum covers the actual header.
    [Fact]
    public void InitialConnectTcpMatchesWireVector()
        => Assert.Equal(Convert.FromHexString("5050827D08000000E80317FC00000000"),
            ZktecoSession.BuildPacket(1000, [], 0, 65534));

    [Fact]
    public void InitialConnectUdpOmitsTcpEnvelope()
        => Assert.Equal(Convert.FromHexString("E80317FC00000000"),
            ZktecoSession.BuildPacket(1000, [], 0, 65534, false));

    [Fact]
    public void ReplyCountersWrapAt65534()
    {
        Assert.Equal((ushort)0, ZktecoSession.NextReply(65534));
        Assert.Equal((ushort)1, ZktecoSession.NextReply(0));
        Assert.Equal((ushort)65534, ZktecoSession.NextReply(65533));
        Assert.Equal(Convert.FromHexString("4C047EE934120100"),
            ZktecoSession.BuildPacket(1100, [], 0x1234, 0, false));
    }

    [Theory]
    [InlineData("0", "617D326B")]
    [InlineData("123456", "267F32EB")]
    public void CommKeyWireVectors(string key, string expected)
        => Assert.Equal(Convert.FromHexString(expected), ZktecoSession.MakeCommKey(key, 0x1234));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("-1")]
    [InlineData("abc")]
    public void InvalidKeysAreNeverGuessed(string? key)
        => Assert.Null(ZktecoSession.MakeCommKey(key, 0x1234));

    [Fact]
    public void DecodeValidAcknowledgementAndRejectCorruption()
    {
        // Independently calculated legacy checksum of 2000 + 0x1234 + 0 = 6660.
        var payload = Convert.FromHexString("D007FBE534120000");
        var response = ZktecoSession.ParsePayload(payload);
        Assert.Equal((ushort)2000, response.Command);
        Assert.Equal((ushort)0x1234, response.SessionId);
        Assert.Equal((ushort)0, response.ReplyId);
        payload[2] ^= 0x80;
        Assert.Equal(DeviceErrorCode.InvalidResponse, Assert.Throws<ZktecoProtocolException>(() => ZktecoSession.ParsePayload(payload)).Code);
        Assert.Throws<ZktecoProtocolException>(() => ZktecoSession.ParsePayload(new byte[7]));
    }

    [Fact]
    public async Task UdpAttendanceIsExplicitlyUnsupportedWithoutNetwork()
    {
        var driver = new ZKTecoDriver(NullLogger<ZKTecoDriver>.Instance);
        var result = await driver.PullPunchesAsync(new DeviceConnection("192.168.10.200", 4370, "udp", null, null), DateTimeOffset.UtcNow, default);
        Assert.False(result.Succeeded);
        Assert.False(result.IsSupported);
        Assert.Equal(DeviceErrorCode.UnsupportedOperation, result.Code);
        Assert.Empty(result.Punches);
    }

    [Fact]
    public async Task ExplicitUdpUsesSuppliedKeyAndDoesNotClaimAttendance()
    {
        var driver = new Mock<IDeviceDriver>();
        driver.SetupGet(x => x.Capabilities).Returns(DeviceCapability.AttendanceEvents | DeviceCapability.DeviceInfo);
        driver.Setup(x => x.GetInfoAsync(It.Is<DeviceConnection>(c => c.Protocol == "udp" && c.CommunicationKey == "0" &&
            c.SourceAddress == "192.168.10.172"), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new DeviceInfoResult(true, "OK", DeviceErrorCode.None, new DeviceInfoDto(null, "fixture", null, null, null, null, null)));
        var factory = new Mock<IDeviceDriverFactory>();
        factory.Setup(x => x.Create("zkteco")).Returns(driver.Object);
        var provider = new ZktecoUdpIdentificationProvider(factory.Object);
        var iface = new NetworkInterfaceInfo("test", "test", OperationalStatus.Up, IPAddress.Parse("192.168.10.172"), 24, false, true);
        var address = IPAddress.Parse("192.168.10.200");
        var outcome = await provider.AuthenticateAsync(address, 4370, iface, new DeviceAuthenticationCredentials(null, null, "0"), default);
        Assert.True(outcome.Succeeded);
        Assert.False(outcome.AttendanceCapable);
        Assert.Null(provider.RegistrationBrand);
        var rejected = await provider.AuthenticateAsync(address, 4370, iface, new DeviceAuthenticationCredentials(null, null, ""), default);
        Assert.Equal(DeviceErrorCode.InvalidCredentials.ToString(), rejected.ErrorCode);
        driver.Verify(x => x.GetInfoAsync(It.IsAny<DeviceConnection>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public void ReasonSevenRemainsStable() => Assert.Equal(7, (int)DeviceErrorCode.Timeout);
}
