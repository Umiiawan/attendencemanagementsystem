using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using AttendanceSystem.Application.DTOs.Devices;
using AttendanceSystem.Application.DTOs.Notifications;
using AttendanceSystem.Application.Abstractions;
using AttendanceSystem.Application.Licensing;
using AttendanceSystem.Application.Settings;
using AttendanceSystem.Application.Services;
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

public sealed class LocalMiddlewareTests
{
    private static DeviceConnection Bio => new("10.1.2.4",443,"https","fixture-user","fixture-password",VendorDeviceId:"42");
    private static DeviceConnection Anviz => new("10.1.2.5",5011,"https",null,"fixture-password",TimeZone:"UTC",VendorDeviceId:"1");
    private static HttpResponseMessage Json(string body, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(body,Encoding.UTF8,"application/json") };
    private static HttpResponseMessage BioLogin()
    {
        var response = Json("""{"Response":{"code":"0"}}""");
        response.Headers.Add("bs-session-id","abcdef123");
        return response;
    }
    private static string Iso(DateTimeOffset time) => time.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffZ",CultureInfo.InvariantCulture);
    private static string BioRow(DateTimeOffset receipt, string device = "42") =>
        $$$"""{"id":"101","server_datetime":"{{{Iso(receipt)}}}","datetime":"{{{Iso(receipt.AddHours(-2))}}}","device_id":{"id":"{{{device}}}"},"event_type_id":{"code":"4096"},"user_id":{"user_id":"17"}}""";
    private const string BioDevices = """{"Response":{"code":"0"},"DeviceCollection":{"rows":[{"id":"42","status":"1","device_type_id":{"name":"BioStation A2"},"firmware_version":"fixture"}]}}""";
    private static HttpResponseMessage BioEvents(string row = "") => Json("{\"Response\":{\"code\":\"0\"},\"EventCollection\":{\"rows\":[" + row + "]}}");
    [Fact]
    public async Task BioStar_AuthenticatedReceiptWindowAndAccessOnly()
    {
        var receipt = DateTimeOffset.UtcNow.AddMinutes(-2);
        var seen = new List<string>();
        using var driver = new BioStar2Driver(NullLogger<BioStar2Driver>.Instance,new FakeHttp.StubHandler(r =>
        {
            var path = r.RequestUri!.AbsolutePath; seen.Add(path);
            Assert.Equal("https",r.RequestUri.Scheme);
            if (path == "/api/login")
            {
                Assert.Contains("fixture-user",r.Content!.ReadAsStringAsync().GetAwaiter().GetResult());
                Assert.False(r.Headers.Contains("bs-session-id"));
                return BioLogin();
            }
            Assert.Equal("abcdef123",r.Headers.GetValues("bs-session-id").Single());
            return path switch
            {
                "/api/devices" => Json(BioDevices),
                "/api/events/search" => VerifyQuery(r,receipt),
                "/api/logout" => Json("""{"Response":{"code":"0"}}"""),
                _ => throw new InvalidOperationException(path)
            };
        }));
        var result = await driver.PullAccessEventsAsync(Bio,receipt.AddSeconds(-5),default);
        Assert.True(result.Succeeded,result.Message);
        var item = Assert.Single(result.Events);
        Assert.Equal("auth_success",item.Result);
        Assert.Equal("42:101",item.VendorEventId);
        Assert.True(item.EventTime < receipt);
        Assert.True(result.NextCursor > receipt);
        Assert.Null(item.RawPayload);
        Assert.Contains("/api/logout",seen);
        Assert.False(driver.Capabilities.HasFlag(DeviceCapability.AttendanceEvents));
        Assert.False((await driver.PullPunchesAsync(Bio,receipt,default)).Succeeded);
    }
    private static HttpResponseMessage VerifyQuery(HttpRequestMessage r,DateTimeOffset receipt)
    {
        using var doc = JsonDocument.Parse(r.Content!.ReadAsStringAsync().GetAwaiter().GetResult());
        var conditions = doc.RootElement.GetProperty("Query").GetProperty("conditions");
        Assert.Equal("device_id.id",conditions[0].GetProperty("column").GetString());
        Assert.Equal("42",conditions[0].GetProperty("values")[0].GetString());
        Assert.Equal("server_datetime",conditions[1].GetProperty("column").GetString());
        return BioEvents(BioRow(receipt));
    }
    [Fact]
    public async Task BioStar_ReceiptCheckpointPersistsAfterRecoveryAndEmptyReplay()
    {
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var receipt = DateTimeOffset.FromUnixTimeMilliseconds(DateTimeOffset.UtcNow.AddMinutes(-2).ToUnixTimeMilliseconds());
        var initial = receipt.AddMinutes(-1);
        var device = new AppDevice { Id=Guid.NewGuid(),Name="BioStar fixture",Brand="suprema-biostar2",IpAddress=Bio.IpAddress,Port=443,Protocol="https",SyncCursor=initial.ToString("O") };
        db.Devices.Add(device);
        await db.SaveChangesAsync();
        var unavailable = true;
        var empty = false;
        using var driver = new BioStar2Driver(NullLogger<BioStar2Driver>.Instance,new FakeHttp.StubHandler(r=>r.RequestUri!.AbsolutePath switch
        {
            "/api/login" => BioLogin(), "/api/devices" => Json(BioDevices),
            "/api/events/search" => unavailable ? Json("{}",HttpStatusCode.ServiceUnavailable) : empty ? BioEvents() : BioEvents(BioRow(receipt)),
            _ => Json("""{"Response":{"code":"0"}}""")
        }));
        var manager = new Mock<IDeviceConnectionManager>();
        manager.Setup(x=>x.GetOrConnectAsync(device.Id,device.Brand,It.IsAny<DeviceConnection>(),It.IsAny<CancellationToken>()))
            .ReturnsAsync((new ConnectedDevice(driver,Bio),"fixture"));
        var license = new Mock<ILicenseEnforcement>();
        license.Setup(x=>x.GetAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new LicenseEnforcement(LicenseMode.Active,true,true,true,true,true,true,30,null));
        var settings = new Mock<ISystemSettingsService>();
        settings.Setup(x=>x.GetAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new SystemSettingsDto("Fixture","UTC",null,null,"",3,15,"","",30,30,24));
        var processor = new Mock<IPunchProcessor>(MockBehavior.Strict);
        var service = new DeviceSyncService(db,manager.Object,new DeviceCredentialResolver(Mock.Of<IDeviceCredentialProtector>(),NullLogger<DeviceCredentialResolver>.Instance),processor.Object,
            new DoorEventIngestionService(db,NullLogger<DoorEventIngestionService>.Instance),license.Object,settings.Object,Mock.Of<IDeviceRealtimeNotifier>(),Mock.Of<IDeviceNotificationService>(),NullLogger<DeviceSyncService>.Instance);
        Assert.False((await service.SyncAsync(device.Id,default)).Succeeded);
        Assert.Equal(initial.ToString("O"),device.SyncCursor);
        unavailable=false;
        var result=await service.SyncAsync(device.Id,default);
        Assert.True(result.Succeeded,result.Message);
        Assert.Equal(1,result.DoorEventsStored);
        var cursor=DateTimeOffset.Parse(device.SyncCursor!,CultureInfo.InvariantCulture);
        Assert.True(cursor>receipt);
        empty=true;
        Assert.True((await service.SyncAsync(device.Id,default)).Succeeded);
        Assert.True(DateTimeOffset.Parse(device.SyncCursor!,CultureInfo.InvariantCulture)>=cursor);
        Assert.Single(await db.DoorEvents.ToListAsync());
        Assert.Empty(await db.AttendanceLogs.ToListAsync());
        processor.VerifyNoOtherCalls();
    }
    [Fact]
    public async Task BioStar_CrossTerminalRowsFailWithoutCursor()
    {
        var receipt = DateTimeOffset.UtcNow.AddMinutes(-2);
        using var driver = new BioStar2Driver(NullLogger<BioStar2Driver>.Instance,new FakeHttp.StubHandler(r => r.RequestUri!.AbsolutePath switch
        {
            "/api/login" => BioLogin(), "/api/devices" => Json(BioDevices), "/api/events/search" => BioEvents(BioRow(receipt,"99")),
            _ => Json("""{"Response":{"code":"0"}}""")
        }));
        var result = await driver.PullAccessEventsAsync(Bio,receipt.AddMinutes(-1),default);
        Assert.False(result.Succeeded); Assert.Empty(result.Events); Assert.Null(result.NextCursor);
    }
    [Fact]
    public async Task BioStar_RejectsPlainHttpAndPublicAddressBeforeSendingCredentials()
    {
        using var driver = new BioStar2Driver(NullLogger<BioStar2Driver>.Instance,new FakeHttp.StubHandler(_ => throw new InvalidOperationException("No request allowed")));
        Assert.False((await driver.GetInfoAsync(Bio with {Protocol="http"},default)).Succeeded);
        Assert.False((await driver.GetInfoAsync(Bio with {IpAddress="8.8.8.8"},default)).Succeeded);
    }

    private const string AnvizDevices = """{"code":200,"command":23,"records":[{"device_id":1,"device_type":"FDEEP3M","device_version":"03.74.D6"}],"count":1}""";
    private const string AnvizRecords = """{"code":200,"command":4,"data":{"device_id":1,"totalcnt":2},"records":[{"userid":1,"checktime":"2026-07-27 09:30:00","backid":16,"rectype":0,"curidx":1},{"userid":1,"checktime":"2026-07-27 09:31:00","backid":16,"rectype":129,"curidx":2}],"count":2}""";
    private static HttpResponseMessage AnvizResponse(HttpRequestMessage r,string records = AnvizRecords)
    {
        if(r.RequestUri!.AbsolutePath == "/api/auth/token")
        {
            Assert.Null(r.Headers.Authorization);
            Assert.DoesNotContain("username",r.Content!.ReadAsStringAsync().GetAwaiter().GetResult());
            return Json("""{"code":200,"token_type":"Bearer","access_token":"fixture.token.value","expires_in":3600}""");
        }
        Assert.Equal("fixture.token.value",r.Headers.Authorization?.Parameter);
        using var doc = JsonDocument.Parse(r.Content!.ReadAsStringAsync().GetAwaiter().GetResult());
        int command = doc.RootElement.GetProperty("command").GetInt32();
        return command switch {23 => Json(AnvizDevices), 4 => Json(records), _ => throw new InvalidOperationException("Unexpected or mutating Anviz command")};
    }
    [Fact]
    public async Task Anviz_CompleteReplaySeparatesAttendanceFromDoorEvents()
    {
        using var driver = new AnvizLocalDriver(NullLogger<AnvizLocalDriver>.Instance,new FakeHttp.StubHandler(r=>AnvizResponse(r)));
        var info = await driver.GetInfoAsync(Anviz,default);
        Assert.True(info.Succeeded,info.Message);
        Assert.Equal("FDEEP3M",info.Info!.Model);
        var p = await driver.PullPunchesAsync(Anviz,DateTimeOffset.UtcNow,default);
        var a = await driver.PullAccessEventsAsync(Anviz,DateTimeOffset.UtcNow,default);
        Assert.True(p.Succeeded,p.Message); Assert.True(a.Succeeded,a.Message);
        Assert.Equal("in",Assert.Single(p.Punches).Direction);
        Assert.Equal("granted",Assert.Single(a.Events).Result);
        Assert.NotEqual(p.Punches[0].VendorEventId,a.Events[0].VendorEventId);
        Assert.Equal(p.Punches[0].VendorEventId, Assert.Single((await driver.PullPunchesAsync(Anviz,DateTimeOffset.UtcNow,default)).Punches).VendorEventId);
        Assert.False((await driver.UnlockAsync(Anviz,0,1,default)).IsSupported);
    }
    [Fact]
    public async Task Anviz_RejectsTruncatedAndUnknownRecords()
    {
        foreach (var payload in new[] { AnvizRecords.Replace("\"totalcnt\":2","\"totalcnt\":3"), AnvizRecords.Replace("\"rectype\":129","\"rectype\":255") })
        {
            using var driver = new AnvizLocalDriver(NullLogger<AnvizLocalDriver>.Instance,new FakeHttp.StubHandler(r=>AnvizResponse(r,payload)));
            var result = await driver.PullPunchesAsync(Anviz,DateTimeOffset.UtcNow,default);
            Assert.False(result.Succeeded); Assert.Empty(result.Punches);
        }
    }

    [Fact]
    public async Task GenericUnauthorizedEndpointDoesNotTriggerVendorCredentialPrompt()
    {
        using var bio = new BioStar2Driver(NullLogger<BioStar2Driver>.Instance,new FakeHttp.StubHandler(_=>Json("{}",HttpStatusCode.Unauthorized)));
        using var anviz = new AnvizLocalDriver(NullLogger<AnvizLocalDriver>.Instance,new FakeHttp.StubHandler(_=>Json("{}",HttpStatusCode.Unauthorized)));
        Assert.False(await bio.ProbeAuthenticationAsync(Bio,default));
        Assert.False(await anviz.ProbeAuthenticationAsync(Anviz,default));
        using var identifiedBio = new BioStar2Driver(NullLogger<BioStar2Driver>.Instance,new FakeHttp.StubHandler(_=>Json("""{"Response":{"code":"10"}}""",HttpStatusCode.Unauthorized)));
        using var identifiedAnviz = new AnvizLocalDriver(NullLogger<AnvizLocalDriver>.Instance,new FakeHttp.StubHandler(_=>Json("""{"code":401,"message":"Token expired."}""",HttpStatusCode.Unauthorized)));
        Assert.True(await identifiedBio.ProbeAuthenticationAsync(Bio,default));
        Assert.True(await identifiedAnviz.ProbeAuthenticationAsync(Anviz,default));
    }

    [Fact]
    public void ExplicitMiddlewareProfilesAndBlockedVendors()
    {
        var factory = new DeviceDriverFactory(NullLoggerFactory.Instance);
        using var bio = (BioStar2Driver)factory.Create("suprema-biostar2");
        using var anviz = (AnvizLocalDriver)factory.Create("anviz-local");
        Assert.True(factory.IsKnownBrand("suprema-biostar2"));
        Assert.False(factory.IsKnownBrand("eSSL"));
        Assert.False(factory.IsKnownBrand("OEM"));
        Assert.Throws<NotSupportedException>(()=>factory.Create("Realtime"));
        Assert.NotNull(DeferredDeviceProtocols.Blocker("Nitgen"));
    }
}
