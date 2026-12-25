using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using AttendanceSystem.Application.Abstractions;
using AttendanceSystem.Application.DTOs.Devices;
using AttendanceSystem.DAL;
using AttendanceSystem.DAL.Drivers;
using AttendanceSystem.Infrastructure.Security;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace AttendanceSystem.UnitTests.Hardware;

public sealed class DeviceCredentialProtectorTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"dsh-phase2-{Guid.NewGuid():N}");

    public DeviceCredentialProtectorTests() => Directory.CreateDirectory(_directory);
    public void Dispose() { try { Directory.Delete(_directory, true); } catch (IOException) { } }

    [Fact]
    public void RoundTrip_EncryptsAndDecryptsWithoutPlaintext()
    {
        var protector = new DeviceCredentialProtector(Path.Combine(_directory, "key.dat"));
        var cipher = protector.Protect("{\"username\":\"admin\",\"password\":\"S3cret!\"}");
        cipher.Should().NotContain("S3cret!");
        protector.Unprotect(cipher).Should().Contain("S3cret!");
    }

    [Fact]
    public void TamperedCiphertext_FailsClosed()
    {
        var protector = new DeviceCredentialProtector(Path.Combine(_directory, "key.dat"));
        var cipher = protector.Protect("hello");
        var bytes = Convert.FromBase64String(cipher);
        bytes[^1] ^= 0xFF;
        var act = () => protector.Unprotect(Convert.ToBase64String(bytes));
        act.Should().Throw<System.Security.Cryptography.CryptographicException>();
    }

    [Fact]
    public void KeyFile_IsOwnerOnlyOnUnix()
    {
        var path = Path.Combine(_directory, "key.dat");
        var protector = new DeviceCredentialProtector(path);
        protector.Protect("x");
        File.Exists(path).Should().BeTrue();
        if (!OperatingSystem.IsWindows())
        {
            var mode = File.GetUnixFileMode(path);
            mode.Should().Be(UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
    }

    [Fact]
    public void DifferentKey_CannotDecrypt()
    {
        var first = new DeviceCredentialProtector(Path.Combine(_directory, "a.key"));
        var second = new DeviceCredentialProtector(Path.Combine(_directory, "b.key"));
        var cipher = first.Protect("secret");
        var act = () => second.Unprotect(cipher);
        act.Should().Throw<System.Security.Cryptography.CryptographicException>();
    }
}

public sealed class DeviceDriverFactoryTests
{
    [Fact]
    public void KnownBrands_AreCreatedCaseInsensitively()
    {
        var factory = new DeviceDriverFactory(NullLoggerFactory.Instance);
        factory.Create("Hikvision").Brand.Should().Be("hikvision");
        factory.Create("zkteco-sdk").Brand.Should().Be("zkteco");
        factory.IsKnownBrand("HikVision-ISAPI").Should().BeTrue();
        factory.IsKnownBrand("dahua-cgi").Should().BeTrue();
        using var dahua = (DahuaCgiDriver)factory.Create("DaHuA");
        dahua.Capabilities.Should().HaveFlag(DeviceCapability.DoorEvents);
        dahua.Capabilities.Should().NotHaveFlag(DeviceCapability.AttendanceEvents);
    }

    [Theory]
    [InlineData("Anviz")]
    [InlineData("Suprema")]
    [InlineData("eSSL")]
    [InlineData("Realtime")]
    [InlineData("Nitgen")]
    [InlineData("AM")]
    [InlineData("OEM")]
    public void UnverifiedVendorBrand_DoesNotSelectAnExistingProtocol(string brand)
    {
        var factory = new DeviceDriverFactory(NullLoggerFactory.Instance);
        factory.IsKnownBrand(brand).Should().BeFalse();
        var act = () => factory.Create(brand);
        act.Should().Throw<NotSupportedException>();
    }

    [Fact]
    public async Task ZKTecoUnsupportedCapabilities_AreExplicitAndNeverSynthetic()
    {
        var driver = new ZKTecoDriver(NullLogger<ZKTecoDriver>.Instance);
        driver.Capabilities.Should().HaveFlag(DeviceCapability.AttendanceEvents);
        var connection = new DeviceConnection("127.0.0.1", 1, "tcp", null, null, 1);
        var events = await driver.PullAccessEventsAsync(connection, DateTimeOffset.UtcNow, default);
        events.Succeeded.Should().BeFalse();
        events.IsSupported.Should().BeFalse();
        events.Events.Should().BeEmpty();
        var door = await driver.UnlockAsync(connection, 1, 3, default);
        door.Succeeded.Should().BeFalse();
        door.IsSupported.Should().BeFalse();
        var user = await driver.SyncEmployeeAsync(connection, new DeviceUserRecord("1001", "Test"), default);
        user.Succeeded.Should().BeFalse();
        user.IsSupported.Should().BeFalse();
    }

    [Fact]
    public async Task HikvisionUnsupportedSynchronization_IsNeverReportedAsSuccess()
    {
        var driver = new HikvisionDriver(NullLogger<HikvisionDriver>.Instance, new FakeHttp.StubHandler(_ => FakeHttp.Xml(HttpStatusCode.OK, "<ResponseStatus><statusCode>1</statusCode></ResponseStatus>")));
        var result = await driver.SyncAsync(new DeviceConnection("10.0.0.5", 80, "http", null, null), default);
        result.Succeeded.Should().BeFalse();
        result.Code.Should().Be(DeviceErrorCode.UnsupportedOperation);
        result.IsSupported.Should().BeFalse();
    }
}

public sealed class HikvisionIsapiTests
{
    private const string DeviceInfoXml = """
        <?xml version="1.0" encoding="UTF-8"?>
        <DeviceInfo xmlns="http://www.hikvision.com/ver20/XMLSchema">
          <deviceName>Front Door</deviceName><model>DS-K1T341</model><serialNumber>SN-123</serialNumber>
          <firmwareVersion>V2.2.0</firmwareVersion><deviceType>AccessControl</deviceType><macAddress>AA:BB:CC:DD:EE:FF</macAddress>
        </DeviceInfo>
        """;

    [Fact]
    public async Task OversizedDeviceInfo_IsRejectedBeforeParsing()
    {
        var oversized = new string('x', 2_000_001);
        var driver = new HikvisionDriver(NullLogger<HikvisionDriver>.Instance,
            new FakeHttp.StubHandler(_ => FakeHttp.Xml(HttpStatusCode.OK, oversized)));
        var info = await driver.GetInfoAsync(new DeviceConnection("10.0.0.5", 80, "http", null, null), default);
        info.Succeeded.Should().BeFalse();
        info.Code.Should().Be(DeviceErrorCode.InvalidResponse);
    }

    [Fact]
    public async Task DeviceInfo_RejectsExternalEntities()
    {
        const string xml = "<!DOCTYPE DeviceInfo [<!ENTITY secret SYSTEM 'file:///etc/passwd'>]><DeviceInfo xmlns='http://www.hikvision.com/ver20/XMLSchema'><model>&secret;</model></DeviceInfo>";
        var driver = new HikvisionDriver(NullLogger<HikvisionDriver>.Instance,
            new FakeHttp.StubHandler(_ => FakeHttp.Xml(HttpStatusCode.OK, xml)));
        var info = await driver.GetInfoAsync(new DeviceConnection("10.0.0.5", 80, "http", null, null), default);
        info.Succeeded.Should().BeFalse();
        info.Code.Should().Be(DeviceErrorCode.InvalidResponse);
    }

    [Fact]
    public async Task GenericDeviceInfoNamespace_IsNotIsapi()
    {
        const string xml = "<DeviceInfo><model>Printer</model></DeviceInfo>";
        var driver = new HikvisionDriver(NullLogger<HikvisionDriver>.Instance,
            new FakeHttp.StubHandler(_ => FakeHttp.Xml(HttpStatusCode.OK, xml)));
        var info = await driver.GetInfoAsync(new DeviceConnection("10.0.0.5", 80, "http", null, null), default);
        info.Succeeded.Should().BeFalse();
        info.Code.Should().Be(DeviceErrorCode.InvalidResponse);
    }

    [Fact]
    public async Task MalformedEventJson_IsRejected()
    {
        var driver = new HikvisionDriver(NullLogger<HikvisionDriver>.Instance,
            new FakeHttp.StubHandler(_ => FakeHttp.Json(HttpStatusCode.OK, "{broken")));
        var pull = await driver.PullPunchesAsync(new DeviceConnection("10.0.0.5", 80, "http", null, null), DateTimeOffset.UtcNow.AddDays(-1), default);
        pull.Succeeded.Should().BeFalse();
        pull.Code.Should().Be(DeviceErrorCode.InvalidResponse);
    }

    [Fact]
    public async Task UnexpectedEventStructure_IsRejected()
    {
        var driver = new HikvisionDriver(NullLogger<HikvisionDriver>.Instance,
            new FakeHttp.StubHandler(_ => FakeHttp.Json(HttpStatusCode.OK, "{}")));
        var pull = await driver.PullPunchesAsync(new DeviceConnection("10.0.0.5", 80, "http", null, null), DateTimeOffset.UtcNow.AddDays(-1), default);
        pull.Succeeded.Should().BeFalse();
        pull.Code.Should().Be(DeviceErrorCode.InvalidResponse);
    }

    [Fact]
    public async Task NonAttendanceAccessEvent_IsNotAnAttendancePunch()
    {
        const string json = """{"AcsEvent":{"totalMatches":1,"InfoList":[{"employeeNoString":"E-7","time":"2026-01-15T04:00:00Z","eventType":"AccessDenied"}]}}""";
        var driver = new HikvisionDriver(NullLogger<HikvisionDriver>.Instance,
            new FakeHttp.StubHandler(_ => FakeHttp.Json(HttpStatusCode.OK, json)));
        var pull = await driver.PullPunchesAsync(new DeviceConnection("10.0.0.5", 80, "http", null, null), DateTimeOffset.UtcNow.AddDays(-1), default);
        pull.Succeeded.Should().BeTrue();
        pull.Punches.Should().BeEmpty();
    }

    [Fact]
    public async Task RedirectResponse_DoesNotFetchAdvertisedLocation()
    {
        var calls = 0;
        var driver = new HikvisionDriver(NullLogger<HikvisionDriver>.Instance,
            new FakeHttp.StubHandler(_ =>
            {
                calls++;
                return new HttpResponseMessage(HttpStatusCode.Redirect)
                {
                    Headers = { Location = new Uri("https://example.com/private") }
                };
            }));
        var info = await driver.GetInfoAsync(new DeviceConnection("10.0.0.5", 80, "http", null, null), default);
        info.Succeeded.Should().BeFalse();
        calls.Should().Be(1);
    }

    [Fact]
    public async Task CancelledRequest_PropagatesCancellation()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var driver = new HikvisionDriver(NullLogger<HikvisionDriver>.Instance,
            new FakeHttp.StubHandler(_ => throw new InvalidOperationException("Request should not be sent")));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            driver.GetInfoAsync(new DeviceConnection("10.0.0.5", 80, "http", null, null), cancellation.Token));
    }

    [Fact]
    public async Task SelfSignedTlsCertificate_IsRejected()
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest("CN=localhost", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddHours(1));
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var server = Task.Run(async () =>
        {
            using var client = await listener.AcceptTcpClientAsync();
            await using var tls = new SslStream(client.GetStream(), false);
            try { await tls.AuthenticateAsServerAsync(certificate); }
            catch (Exception exception) when (exception is IOException or System.Security.Authentication.AuthenticationException) { }
        });
        var driver = new HikvisionDriver(NullLogger<HikvisionDriver>.Instance);
        var info = await driver.GetInfoAsync(new DeviceConnection("127.0.0.1", port, "https", null, null, 3), default);
        info.Succeeded.Should().BeFalse();
        info.Code.Should().Be(DeviceErrorCode.NetworkUnreachable);
        await server;
    }

    [Fact]
    public async Task DeviceInfo_IsParsedFromXml()
    {
        var driver = new HikvisionDriver(NullLogger<HikvisionDriver>.Instance, new FakeHttp.StubHandler(_ => FakeHttp.Xml(HttpStatusCode.OK, DeviceInfoXml)));
        var info = await driver.GetInfoAsync(new DeviceConnection("10.0.0.5", 80, "http", "admin", "pw"), default);
        info.Succeeded.Should().BeTrue();
        info.Info!.Model.Should().Be("DS-K1T341");
        info.Info.SerialNumber.Should().Be("SN-123");
    }

    [Fact]
    public async Task Unauthorized_ReturnsAuthenticationFailure()
    {
        var driver = new HikvisionDriver(NullLogger<HikvisionDriver>.Instance, new FakeHttp.StubHandler(_ => FakeHttp.Xml(HttpStatusCode.Unauthorized, string.Empty)));
        var info = await driver.GetInfoAsync(new DeviceConnection("10.0.0.5", 80, "http", "admin", "bad"), default);
        info.Succeeded.Should().BeFalse();
        info.Code.Should().Be(DeviceErrorCode.AuthenticationFailed);
    }

    [Fact]
    public async Task Punches_KeepVendorEventIdAndNormalizeUtc()
    {
        const string json = """
            {"AcsEvent":{"totalMatches":1,"InfoList":[{"employeeNoString":"E-7","time":"2026-01-15T04:00:00+00:00","currentVerifyMode":"fingerprint","attendanceStatus":"checkIn","serialNo":42}]}}
            """;
        var driver = new HikvisionDriver(NullLogger<HikvisionDriver>.Instance, new FakeHttp.StubHandler(_ => FakeHttp.Json(HttpStatusCode.OK, json)));
        var pull = await driver.PullPunchesAsync(new DeviceConnection("10.0.0.5", 80, "http", null, null), DateTimeOffset.UtcNow.AddDays(-1), default);
        pull.Succeeded.Should().BeTrue();
        pull.Punches.Should().ContainSingle();
        pull.Punches[0].VendorEventId.Should().Be("42");
        pull.Punches[0].Direction.Should().Be("in");
        pull.Punches[0].PunchTime.UtcDateTime.Should().Be(new DateTime(2026, 1, 15, 4, 0, 0, DateTimeKind.Utc));
    }

    [Fact]
    public async Task BareLocalTime_UsesDeviceTimeZone()
    {
        const string json = """
            {"AcsEvent":{"totalMatches":1,"InfoList":[{"employeeNoString":"E-7","time":"2026-01-15T09:00:00","attendanceStatus":"checkIn"}]}}
            """;
        var driver = new HikvisionDriver(NullLogger<HikvisionDriver>.Instance, new FakeHttp.StubHandler(_ => FakeHttp.Json(HttpStatusCode.OK, json)));
        var connection = new DeviceConnection("10.0.0.5", 80, "http", null, null, 5, "Asia/Karachi");
        var pull = await driver.PullPunchesAsync(connection, DateTimeOffset.UtcNow.AddDays(-1), default);
        pull.Punches.Single().PunchTime.UtcDateTime.Should().Be(new DateTime(2026, 1, 15, 4, 0, 0, DateTimeKind.Utc));
    }

    [Fact]
    public async Task Pagination_FollowsTotalMatches()
    {
        var call = 0;
        var handler = new FakeHttp.StubHandler(_ =>
        {
            call++;
            var body = call == 1
                ? """{"AcsEvent":{"totalMatches":31,"InfoList":[{"employeeNoString":"E-1","time":"2026-01-15T04:00:00Z","attendanceStatus":"checkIn"}]}}"""
                : """{"AcsEvent":{"totalMatches":31,"InfoList":[{"employeeNoString":"E-2","time":"2026-01-15T12:00:00Z","attendanceStatus":"checkOut"}]}}""";
            return FakeHttp.Json(HttpStatusCode.OK, body);
        });
        var driver = new HikvisionDriver(NullLogger<HikvisionDriver>.Instance, handler);
        var pull = await driver.PullPunchesAsync(new DeviceConnection("10.0.0.5", 80, "http", null, null), DateTimeOffset.UtcNow.AddDays(-1), default);
        pull.Punches.Should().HaveCount(2);
        call.Should().Be(2);
    }

    [Fact]
    public async Task AccessEvents_NormalizeDeniedAndAlarmTypes()
    {
        const string json = """
            {"AcsEvent":{"totalMatches":3,"InfoList":[
              {"employeeNoString":"E-1","time":"2026-01-15T04:00:00Z","eventType":"AccessGranted","doorNo":1,"serialNo":1},
              {"cardNo":"9988","time":"2026-01-15T05:00:00Z","eventType":"AccessDenied","doorNo":1,"serialNo":2},
              {"employeeNoString":"E-2","time":"2026-01-15T06:00:00Z","eventType":"DoorForcedOpen","doorNo":2,"serialNo":3}]}}
            """;
        var driver = new HikvisionDriver(NullLogger<HikvisionDriver>.Instance, new FakeHttp.StubHandler(_ => FakeHttp.Json(HttpStatusCode.OK, json)));
        var pull = await driver.PullAccessEventsAsync(new DeviceConnection("10.0.0.5", 80, "http", null, null), DateTimeOffset.UtcNow.AddDays(-1), default);
        pull.Succeeded.Should().BeTrue();
        pull.Events.Select(x => x.Result).Should().Equal("granted", "denied", "forced");
        pull.Events.Select(x => x.DoorIndex).Should().Equal(1, 1, 2);
    }

    [Fact]
    public async Task RemoteDoorCommand_RejectionIsReportedAsFailure()
    {
        var handler = new FakeHttp.StubHandler(_ => FakeHttp.Xml(HttpStatusCode.OK, "<ResponseStatus><statusCode>6</statusCode><statusString>error</statusString></ResponseStatus>"));
        var driver = new HikvisionDriver(NullLogger<HikvisionDriver>.Instance, handler);
        var result = await driver.UnlockAsync(new DeviceConnection("10.0.0.5", 80, "http", null, null), 1, 5, default);
        result.Succeeded.Should().BeFalse();
        result.Code.Should().Be(DeviceErrorCode.Rejected);
    }

}


internal static class FakeHttp
{
    internal sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(responder(request));
    }

    internal static HttpResponseMessage Xml(HttpStatusCode status, string body)
        => new(status) { Content = new StringContent(body, Encoding.UTF8, "application/xml") };

    internal static HttpResponseMessage Json(HttpStatusCode status, string body)
        => new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
}
