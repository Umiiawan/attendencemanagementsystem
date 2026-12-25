using System.Net;
using System.Net.NetworkInformation;
using AttendanceSystem.Application.Common.Network;
using AttendanceSystem.Application.Common.Network.Discovery;
using AttendanceSystem.Application.DTOs.Devices;
using AttendanceSystem.DAL;
using AttendanceSystem.Infrastructure.DeviceFingerprinting;
using FluentAssertions;
using Moq;
using Xunit;

namespace AttendanceSystem.UnitTests.DeviceFingerprinting;

public class ProtocolIdentificationProviderTests
{
    private static NetworkInterfaceInfo Interface() =>
        new("eth0", "Ethernet", OperationalStatus.Up, IPAddress.Parse("192.168.1.100"), 24, true, false);

    private static IDeviceDriverFactory Factory(IDeviceDriver driver, string brand)
    {
        var factory = new Mock<IDeviceDriverFactory>();
        factory.Setup(f => f.Create(brand)).Returns(driver);
        return factory.Object;
    }

    private static IDeviceDriver Driver(DeviceInfoResult info, DeviceCapability capabilities)
    {
        var driver = new Mock<IDeviceDriver>();
        driver.Setup(d => d.Capabilities).Returns(capabilities);
        driver.Setup(d => d.GetInfoAsync(It.IsAny<DeviceConnection>(), It.IsAny<CancellationToken>())).ReturnsAsync(info);
        return driver.Object;
    }

    [Fact]
    public async Task Zkteco_ValidHandshake_ReportsProtocolVerified()
    {
        var driver = Driver(new DeviceInfoResult(true, "ok", DeviceErrorCode.None,
            new DeviceInfoDto("ZKTeco", "K50", "SN-1", "6.60", "terminal", "aa:bb:cc:dd:ee:ff", "name")),
            DeviceCapability.DeviceInfo | DeviceCapability.AttendanceEvents);
        var provider = new ZktecoIdentificationProvider(Factory(driver, "zkteco"));

        var result = await provider.IdentifyAsync(IPAddress.Parse("192.168.1.5"), 4370, Interface(), CancellationToken.None);

        result.Verified.Should().BeTrue();
        result.Manufacturer.Should().Be("ZKTeco");
        result.SerialNumber.Should().Be("SN-1");
        result.Capabilities.Should().Contain("attendance-retrieval:adapter-supported");
    }

    [Fact]
    public async Task Zkteco_AuthenticationFailure_ReportsAuthRequirement()
    {
        var driver = Driver(new DeviceInfoResult(false, "key required", DeviceErrorCode.AuthenticationFailed, null),
            DeviceCapability.DeviceInfo);
        var provider = new ZktecoIdentificationProvider(Factory(driver, "zkteco"));

        var result = await provider.IdentifyAsync(IPAddress.Parse("192.168.1.5"), 4370, Interface(), CancellationToken.None);

        result.Verified.Should().BeFalse();
        result.AuthenticationRequirement.Should().Contain("communication key");
    }

    [Fact]
    public async Task Zkteco_InvalidResponse_IsNotVerifiedAndNoAuthGuessed()
    {
        var driver = Driver(new DeviceInfoResult(false, "not zkteco", DeviceErrorCode.InvalidResponse, null),
            DeviceCapability.DeviceInfo);
        var provider = new ZktecoIdentificationProvider(Factory(driver, "zkteco"));

        var result = await provider.IdentifyAsync(IPAddress.Parse("192.168.1.5"), 4370, Interface(), CancellationToken.None);

        result.Verified.Should().BeFalse();
        result.AuthenticationRequirement.Should().BeNull();
    }

    [Fact]
    public async Task Hikvision_ValidIsapi_ReportsProtocolVerified()
    {
        var driver = Driver(new DeviceInfoResult(true, "ok", DeviceErrorCode.None,
            new DeviceInfoDto("Hikvision", "DS-K1T", "SN-2", "V5.0", "access terminal", "11:22:33:44:55:66", "door")),
            DeviceCapability.DeviceInfo | DeviceCapability.AttendanceEvents | DeviceCapability.DoorEvents);
        var provider = new HikvisionIdentificationProvider(Factory(driver, "hikvision"));

        var result = await provider.IdentifyAsync(IPAddress.Parse("192.168.1.5"), 80, Interface(), CancellationToken.None);

        result.Verified.Should().BeTrue();
        result.Manufacturer.Should().Be("Hikvision");
        result.Model.Should().Be("DS-K1T");
        result.Capabilities.Should().Contain("attendance-retrieval:adapter-supported");
    }

    [Fact]
    public async Task Hikvision_AuthenticationFailure_ReportsAuthRequirement()
    {
        var driver = Driver(new DeviceInfoResult(false, "401", DeviceErrorCode.AuthenticationFailed, null),
            DeviceCapability.DeviceInfo);
        var provider = new HikvisionIdentificationProvider(Factory(driver, "hikvision"));

        var result = await provider.IdentifyAsync(IPAddress.Parse("192.168.1.5"), 80, Interface(), CancellationToken.None);

        result.Verified.Should().BeFalse();
        result.AuthenticationRequirement.Should().Contain("username/password");
    }

    [Fact]
    public async Task Hikvision_GenericHttpServer_IsNotVerified()
    {
        var driver = Driver(new DeviceInfoResult(false, "generic http", DeviceErrorCode.InvalidResponse, null),
            DeviceCapability.DeviceInfo);
        var provider = new HikvisionIdentificationProvider(Factory(driver, "hikvision"));

        var result = await provider.IdentifyAsync(IPAddress.Parse("192.168.1.5"), 80, Interface(), CancellationToken.None);

        result.Verified.Should().BeFalse();
        result.AuthenticationRequirement.Should().BeNull();
    }

    [Fact]
    public async Task Hikvision_GenericXmlWithoutIsapiMetadata_IsRejected()
    {
        // The driver reports success for any parseable XML; identification must reject a response
        // with no ISAPI device metadata so an ordinary HTTP/XML server is not misclassified.
        var driver = Driver(new DeviceInfoResult(true, "ok", DeviceErrorCode.None,
            new DeviceInfoDto("Hikvision", null, null, null, null, null, null)),
            DeviceCapability.DeviceInfo);
        var provider = new HikvisionIdentificationProvider(Factory(driver, "hikvision"));

        var result = await provider.IdentifyAsync(IPAddress.Parse("192.168.1.5"), 80, Interface(), CancellationToken.None);

        result.Verified.Should().BeFalse();
    }
}
