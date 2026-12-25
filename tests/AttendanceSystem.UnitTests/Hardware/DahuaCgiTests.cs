using System.Globalization;
using System.Net;
using System.Text;
using AttendanceSystem.Application.DTOs.Devices;
using AttendanceSystem.Application.Abstractions;
using AttendanceSystem.Application.Licensing;
using AttendanceSystem.Application.Settings;
using AttendanceSystem.Application.Services;
using AttendanceSystem.Application.DTOs.Notifications;
using AttendanceSystem.Infrastructure.Persistence;
using AttendanceSystem.Infrastructure.Realtime;
using AttendanceSystem.Infrastructure.Security;
using AttendanceSystem.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Moq;
using AttendanceSystem.DAL;
using AttendanceSystem.DAL.Drivers;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace AttendanceSystem.UnitTests.Hardware;

public sealed class DahuaCgiTests
{
    private static DeviceConnection Connection => new("10.1.2.3", 80, "http", "fixture-user", "fixture-password");
    private static HttpResponseMessage Response(HttpStatusCode status, string body) => new(status) { Content = new StringContent(body, Encoding.UTF8, "text/plain") };
    private static HttpResponseMessage Metadata(HttpRequestMessage request, string model = "ASI6213J-MW") => request.RequestUri!.Query switch
    {
        "?action=getSystemInfo" => Response(HttpStatusCode.OK, $"serialNumber=FIXTURE-SERIAL\ndeviceType={model}\nhardwareVersion=1.0"),
        "?action=getVendor" => Response(HttpStatusCode.OK, "vendor=Dahua"),
        "?action=getSoftwareVersion" => Response(HttpStatusCode.OK, "version=fixture-version"),
        _ => Response(HttpStatusCode.OK, "totalCount=0\nfound=0")
    };
    private static DahuaCgiDriver Driver(Func<HttpRequestMessage, HttpResponseMessage> handler) => new(NullLogger<DahuaCgiDriver>.Instance, new FakeHttp.StubHandler(handler));

    [Fact]
    public async Task AccessOnlySync_RecoversWithDurableCursorAndNeverCreatesAttendance()
    {
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var eventTime = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.AddMinutes(-2).ToUnixTimeSeconds());
        var initial = eventTime.AddMinutes(-1);
        var device = new AppDevice { Id = Guid.NewGuid(), Name = "Dahua fixture", Brand = "dahua", IpAddress = "10.1.2.3", Port = 80, Protocol = "http", SyncCursor = initial.ToString("O") };
        db.Devices.Add(device);
        await db.SaveChangesAsync();
        var unavailable = true;
        using var driver = Driver(r => unavailable ? Response(HttpStatusCode.ServiceUnavailable, "") :
            r.RequestUri!.AbsolutePath.Contains("recordFinder") && r.RequestUri.Query.Contains("count=100") ? Response(HttpStatusCode.OK, Page(eventTime.ToUnixTimeSeconds())) : Metadata(r));
        var manager = new Mock<IDeviceConnectionManager>();
        manager.Setup(x => x.GetOrConnectAsync(device.Id, "dahua", It.IsAny<DeviceConnection>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((new ConnectedDevice(driver, Connection), "fixture"));
        var license = new Mock<ILicenseEnforcement>();
        license.Setup(x => x.GetAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new LicenseEnforcement(LicenseMode.Active, true, true, true, true, true, true, 30, null));
        var settings = new Mock<ISystemSettingsService>();
        settings.Setup(x => x.GetAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new SystemSettingsDto("Fixture", "UTC", null, null, "", 3, 15, "", "", 30, 30, 24));
        var processor = new Mock<IPunchProcessor>(MockBehavior.Strict);
        var service = new DeviceSyncService(db, manager.Object, new DeviceCredentialResolver(Mock.Of<IDeviceCredentialProtector>(), NullLogger<DeviceCredentialResolver>.Instance), processor.Object,
            new DoorEventIngestionService(db, NullLogger<DoorEventIngestionService>.Instance), license.Object, settings.Object, Mock.Of<IDeviceRealtimeNotifier>(), Mock.Of<IDeviceNotificationService>(), NullLogger<DeviceSyncService>.Instance);
        Assert.False((await service.SyncAsync(device.Id, default)).Succeeded);
        Assert.Equal(initial.ToString("O"), device.SyncCursor);
        Assert.Equal(1, device.ConsecutiveFailures);
        Assert.NotNull(device.NextAttemptAt);
        unavailable = false;
        var abandoned = new AppDeviceSyncRun { Id = Guid.NewGuid(), DeviceId = device.Id, StartedAt = DateTimeOffset.UtcNow.AddMinutes(-5), Stage = "retrieving" };
        db.DeviceSyncRuns.Add(abandoned);
        await db.SaveChangesAsync();
        var recovered = await service.SyncAsync(device.Id, default);
        Assert.True(recovered.Succeeded, recovered.Message);
        Assert.Equal(1, recovered.DoorEventsStored);
        Assert.Equal(0, recovered.PunchesStored);
        Assert.Equal(eventTime.ToString("O"), device.SyncCursor);
        Assert.Equal(0, device.ConsecutiveFailures);
        Assert.Null(device.NextAttemptAt);
        Assert.Equal(0, (await service.SyncAsync(device.Id, default)).DoorEventsStored);
        Assert.Null(device.LastAttendanceSyncAt);
        Assert.NotNull(device.LastSyncAt);
        var runs = await db.DeviceSyncRuns.OrderBy(x => x.StartedAt).ToListAsync();
        Assert.Equal(4, runs.Count);
        Assert.Equal("interrupted", abandoned.Stage);
        Assert.Null(abandoned.CompletedAt);
        Assert.Single(runs, x => x.Stage == "failed");
        var firstSuccess = runs.First(x => x.Stage == "completed");
        Assert.Equal(1, firstSuccess.AccessStored);
        Assert.Equal(0, firstSuccess.AttendanceStored);
        device.ScheduledSyncEnabled = false;
        await db.SaveChangesAsync();
        Assert.False((await service.SyncAsync(device.Id, default, scheduled: true)).Succeeded);
        Assert.Equal(4, await db.DeviceSyncRuns.CountAsync());

        Assert.Single(await db.DoorEvents.ToListAsync());
        Assert.Empty(await db.AttendanceLogs.ToListAsync());
        processor.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task VerifiesDocumentedFamilyAndAccessEndpointWithoutAttendanceClaim()
    {
        using var driver = Driver(r => Metadata(r));
        var result = await driver.GetInfoAsync(Connection, default);
        Assert.True(result.Succeeded, result.Message);
        Assert.Equal("ASI6213J-MW", result.Info!.Model);
        Assert.Equal("Dahua", result.Info.Manufacturer);
        Assert.Equal("fixture-version", result.Info.FirmwareVersion);
        Assert.True(driver.Capabilities.HasFlag(DeviceCapability.DoorEvents));
        Assert.False(driver.Capabilities.HasFlag(DeviceCapability.AttendanceEvents));
        var punches = await driver.PullPunchesAsync(Connection, DateTimeOffset.UtcNow, default);
        Assert.False(punches.IsSupported);
        Assert.False(punches.Succeeded);
    }

    [Theory]
    [InlineData("IPC-HF3300")]
    [InlineData("ASI8213")]
    public async Task UnsupportedModelsNeverPass(string model)
    {
        using var driver = Driver(r => Metadata(r, model));
        var result = await driver.TestConnectionAsync(Connection, default);
        Assert.False(result.Connected);
        Assert.Equal(DeviceErrorCode.UnsupportedOperation, result.Code);
    }

    [Theory]
    [InlineData(401, DeviceErrorCode.AuthenticationFailed)]
    [InlineData(403, DeviceErrorCode.Forbidden)]
    [InlineData(302, DeviceErrorCode.InvalidResponse)]
    [InlineData(503, DeviceErrorCode.NetworkUnreachable)]
    public async Task HttpFailuresRemainExplicit(int status, DeviceErrorCode code)
    {
        using var driver = Driver(_ => Response((HttpStatusCode)status, ""));
        var result = await driver.GetInfoAsync(Connection, default);
        Assert.False(result.Succeeded);
        Assert.Equal(code, result.Code);
        Assert.Null(result.Info);
    }

    [Fact]
    public async Task OversizedPayloadRejected()
    {
        using var driver = Driver(_ => Response(HttpStatusCode.OK, new string('x', 2_000_001)));
        Assert.Equal(DeviceErrorCode.InvalidResponse, (await driver.GetInfoAsync(Connection, default)).Code);
    }

    [Fact]
    public async Task GenericHttpCannotVerifyEvenWithValidLookingModel()
    {
        using var driver = Driver(r => r.RequestUri!.AbsolutePath.Contains("magicBox") ? Metadata(r) : Response(HttpStatusCode.OK, "<html>not a record page</html>"));
        Assert.False((await driver.GetInfoAsync(Connection, default)).Succeeded);
    }

    [Fact]
    public async Task PublicHostAndArbitraryDnsRejectedBeforeTransport()
    {
        using var driver = Driver(_ => throw new InvalidOperationException("Forbidden request"));
        foreach (var host in new[] { "8.8.8.8", "example.test" })
            Assert.Equal(DeviceErrorCode.InvalidCredentials, (await driver.GetInfoAsync(Connection with { IpAddress = host }, default)).Code);
    }

    private static string Page(long seconds, string status = "1", int rec = 123) => $"totalCount=1\nfound=1\nrecords[0].RecNo={rec}\nrecords[0].CreateTime={seconds}\nrecords[0].UserID=employee-1\nrecords[0].Status={status}\nrecords[0].Door=0\nrecords[0].Password=fixture-secret\nrecords[0].URL=http://example.test/secret";

    [Fact]
    public void NormalizesUtcAndDropsSensitiveFields()
    {
        const long time = 1700000000;
        Assert.True(DahuaCgiDriver.TryPage(Page(time), 100, time, time, out var total, out var events));
        Assert.Equal(1, total);
        var item = Assert.Single(events);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(time), item.EventTime);
        Assert.Equal("123", item.VendorEventId);
        Assert.Equal("employee-1", item.EmployeeCode);
        Assert.Equal("granted", item.Result);
        Assert.Null(item.RawPayload);
        Assert.True(DahuaCgiDriver.TryPage(Page(time, "0"), 100, time, time, out _, out events));
        Assert.Equal("denied", Assert.Single(events).Result);
    }

    [Theory]
    [InlineData("totalCount=1\nfound=0")]
    [InlineData("totalCount=0\nfound=1")]
    [InlineData("totalCount=1\nfound=1\nrecords[0].RecNo=1")]
    [InlineData("totalCount=0\nfound=0\ntotalCount=1")]
    public void MalformedRecordPagesRejected(string body) => Assert.False(DahuaCgiDriver.TryPage(body, 100, 0, 2000000000, out _, out _));

    [Fact]
    public async Task CompleteWindowAndStableRecordId()
    {
        var since = DateTimeOffset.UtcNow.AddMinutes(-2);
        var time = since.AddSeconds(1).ToUnixTimeSeconds();
        using var driver = Driver(r => r.RequestUri!.AbsolutePath.Contains("recordFinder") && r.RequestUri.Query.Contains("count=100")
            ? Response(HttpStatusCode.OK, Page(time)) : Metadata(r));
        var result = await driver.PullAccessEventsAsync(Connection, since, default);
        Assert.True(result.Succeeded, result.Message);
        Assert.Equal("123", Assert.Single(result.Events).VendorEventId);
    }

    [Fact]
    public async Task SaturatedSingleSecondFailsRatherThanSkippingRecords()
    {
        var since = DateTimeOffset.UtcNow;
        var time = since.ToUnixTimeSeconds();
        using var driver = Driver(r => r.RequestUri!.AbsolutePath.Contains("recordFinder") && r.RequestUri.Query.Contains("count=100")
            ? Response(HttpStatusCode.OK, Page(time).Replace("totalCount=1", "totalCount=2")) : Metadata(r));
        var result = await driver.PullAccessEventsAsync(Connection, since, default);
        Assert.False(result.Succeeded);
        Assert.Empty(result.Events);
    }

    [Fact]
    public async Task CallerCancellationPropagates()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        using var driver = new DahuaCgiDriver(NullLogger<DahuaCgiDriver>.Instance, new CancelledHandler());
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => driver.GetInfoAsync(Connection, cts.Token));
    }
    private sealed class CancelledHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => Task.FromCanceled<HttpResponseMessage>(ct);
    }
}
