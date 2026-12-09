using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AttendanceSystem.Application.Licensing;
using AttendanceSystem.Application.Abstractions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using AttendanceSystem.Infrastructure.Services;
using AttendanceSystem.VendorTool;
using AttendanceSystem.Application.DTOs.Attendance;
using AttendanceSystem.Application.Services;
using AttendanceSystem.Infrastructure.Persistence;
using Testcontainers.PostgreSql;
using Xunit;

namespace AttendanceSystem.IntegrationTests.Api;

public sealed class PostgreSqlFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder()
        .WithImage("postgres:16-alpine")
        .WithDatabase("attendance_test")
        .WithUsername("attendance_test")
        .WithPassword("attendance_test_only")
        .Build();
    public string ConnectionString => _container.GetConnectionString();
    public Task InitializeAsync() => _container.StartAsync();
    public Task DisposeAsync() => _container.DisposeAsync().AsTask();
}

public sealed class DevicesApiTests(PostgreSqlFixture postgres) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    private WebApplicationFactory<Program> _factory = null!;
    private HttpClient _client = null!;
    private readonly Dictionary<string, string?> _originalEnvironment = new();
    private string _privateKeyPath = string.Empty;
    private string _licenseTempDirectory = string.Empty;

    public async Task InitializeAsync()
    {
        SetEnvironment("ConnectionStrings__Default", postgres.ConnectionString);
        SetEnvironment("Jwt__Issuer", "AttendanceSystem.Tests");
        SetEnvironment("Jwt__Audience", "AttendanceSystem.Tests");
        SetEnvironment("Jwt__Key", $"test-jwt-{Guid.NewGuid():N}-{Guid.NewGuid():N}");
        SetEnvironment("License__HardwareId", new string('a', 64));
        _licenseTempDirectory = Path.Combine(Path.GetTempPath(), $"attendance-license-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_licenseTempDirectory);
        _privateKeyPath = Path.Combine(_licenseTempDirectory, "ephemeral-private.pem");
        using (var rsa = RSA.Create(2048))
        {
            File.WriteAllText(_privateKeyPath, rsa.ExportPkcs8PrivateKeyPem());
            SetEnvironment("License__PublicKeyPem", rsa.ExportSubjectPublicKeyInfoPem());
        }
        SetEnvironment("Cors__AllowedOrigins__0", "http://localhost");
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            builder.ConfigureTestServices(services =>
            {
                services.AddAuthentication(options =>
                {
                    options.DefaultAuthenticateScheme = "Test";
                    options.DefaultChallengeScheme = "Test";
                    options.DefaultForbidScheme = "Test";
                }).AddScheme<AuthenticationSchemeOptions, TestAuthenticationHandler>("Test", _ => { });
                services.RemoveAll<ILicenseService>();
                services.AddSingleton<ILicenseService, ActiveTestLicenseService>();
            });
        });
        _client = _factory.CreateClient();
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AttendanceSystem.Infrastructure.Persistence.AppDbContext>();
        await db.Database.EnsureDeletedAsync();
        await db.Database.MigrateAsync();
    }

    [Fact]
    public async Task FreshDatabase_AppliesMigrationsAndRetainsHistoryAfterRestart()
    {
        using var firstScope = _factory.Services.CreateScope();
        var firstDb = firstScope.ServiceProvider.GetRequiredService<AttendanceSystem.Infrastructure.Persistence.AppDbContext>();
        var applied = (await firstDb.Database.GetAppliedMigrationsAsync()).ToArray();
        Assert.True(applied.Length >= 7, $"expected at least the seven shipped migrations, found {applied.Length}");
        var hasDevices = await firstDb.Database.SqlQueryRaw<int>("SELECT count(*)::int AS \"Value\" FROM information_schema.tables WHERE table_schema='public' AND table_name='devices'").SingleAsync();
        var hasOutboxIndex = await firstDb.Database.SqlQueryRaw<int>("SELECT count(*)::int AS \"Value\" FROM pg_indexes WHERE schemaname='public' AND indexname='idx_event_outbox_pending'").SingleAsync();
        Assert.Equal(1, hasDevices);
        Assert.Equal(1, hasOutboxIndex);

        using var restartedScope = _factory.Services.CreateScope();
        var restartedDb = restartedScope.ServiceProvider.GetRequiredService<AttendanceSystem.Infrastructure.Persistence.AppDbContext>();
        Assert.Equal(applied, (await restartedDb.Database.GetAppliedMigrationsAsync()).ToArray());
    }

    [Fact]
    public async Task Bootstrap_CreatesAdminHashAndAllowsLogin_AndRejectsRepeat()
    {
        await BootstrapAsync("first-admin", "CorrectHorseBattery9!");
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AttendanceSystem.Infrastructure.Persistence.AppDbContext>();
        var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher>();
        var user = await db.Users.SingleAsync(x => x.Username == "first-admin");
        Assert.Equal("admin", user.Role);
        Assert.NotEqual("CorrectHorseBattery9!", user.PasswordHash);
        Assert.True(hasher.Verify("CorrectHorseBattery9!", user.PasswordHash));
        Assert.True(await db.InstallationStates.AnyAsync(x => x.Id == 1 && x.BootstrapCompletedAt != null));

        var login = await _client.PostAsJsonAsync("/api/v1/auth/login", new { username = "first-admin", password = "CorrectHorseBattery9!" });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        using var loginJson = System.Text.Json.JsonDocument.Parse(await login.Content.ReadAsStringAsync());
        Assert.Equal("admin", loginJson.RootElement.GetProperty("user").GetProperty("role").GetString());

        await Assert.ThrowsAsync<InvalidOperationException>(() => BootstrapAsync("second-admin", "DifferentPassword9!"));
    }

    [Fact]
    public async Task Bootstrap_RejectsInvalidSecret()
    {
        using var scope = _factory.Services.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<AdministratorBootstrapService>();
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.BootstrapAsync(
            new string('s', 48), new string('x', 48), "Test Admin", "test-admin", "CorrectHorseBattery9!"));
        var db = scope.ServiceProvider.GetRequiredService<AttendanceSystem.Infrastructure.Persistence.AppDbContext>();
        Assert.False(await db.Users.AnyAsync(x => x.Role == "admin"));
    }

    [Fact]
    public async Task Bootstrap_ConcurrentRequestsCreateOnlyOneAdmin()
    {
        var attempts = await Task.WhenAll(
            AttemptBootstrapAsync("parallel-admin"),
            AttemptBootstrapAsync("parallel-admin"));
        Assert.Equal(1, attempts.Count(x => x));
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AttendanceSystem.Infrastructure.Persistence.AppDbContext>();
        Assert.Equal(1, await db.Users.CountAsync(x => x.Role == "admin"));
    }

    [Fact]
    public async Task License_ValidOfflineLicenseImportsAndMatchesHwid()
    {
        var generated = LicenseSigner.Create(_privateKeyPath, new string('a', 64), "Integration Customer", "customer@example.test", 6, 7, "standard");
        var response = await ImportLicenseAsync(generated);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var scope = _factory.Services.CreateScope();
        var licensing = scope.ServiceProvider.GetRequiredService<AttendanceSystem.Application.Services.ILicenseManagementService>();
        var actual = await ((AttendanceSystem.Application.Licensing.ILicenseService)licensing).GetStatusAsync();
        Assert.Equal("Active", actual.Status);
        Assert.False(actual.IsReadOnly);
    }

    [Fact]
    public async Task License_TamperedSignatureAndHardwareMismatchAreRejected()
    {
        var valid = LicenseSigner.Create(_privateKeyPath, new string('a', 64), "Integration Customer", "customer@example.test", 6, 7, "standard");
        var tampered = valid with { Signature = Convert.ToBase64String(RandomNumberGenerator.GetBytes(256)) };
        Assert.Equal(HttpStatusCode.BadRequest, (await ImportLicenseAsync(tampered)).StatusCode);

        var wrongHardware = LicenseSigner.Create(_privateKeyPath, new string('b', 64), "Integration Customer", "customer@example.test", 6, 7, "standard");
        Assert.Equal(HttpStatusCode.BadRequest, (await ImportLicenseAsync(wrongHardware)).StatusCode);
    }

    [Fact]
    public async Task License_ExpiredLicenseUsesGraceThenReadOnly()
    {
        var graceLicense = CreateSignedLicense(new string('a', 64), DateTime.UtcNow.AddDays(-2), DateTime.UtcNow.AddDays(-1), 7);
        Assert.Equal(HttpStatusCode.OK, (await ImportLicenseAsync(graceLicense)).StatusCode);
        using (var scope = _factory.Services.CreateScope())
        {
            var licensing = scope.ServiceProvider.GetRequiredService<AttendanceSystem.Application.Services.ILicenseManagementService>();
            var grace = await ((AttendanceSystem.Application.Licensing.ILicenseService)licensing).GetStatusAsync();
            Assert.Equal("Grace", grace.Status);
            Assert.False(grace.IsReadOnly);
        }

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AttendanceSystem.Infrastructure.Persistence.AppDbContext>();
            var active = await db.Licenses.SingleAsync();
            active.ExpiresAt = DateTimeOffset.UtcNow.AddDays(-30);
            active.GraceDays = 7;
            await db.SaveChangesAsync();
            var licensing = scope.ServiceProvider.GetRequiredService<AttendanceSystem.Application.Services.ILicenseManagementService>();
            var expired = await ((AttendanceSystem.Application.Licensing.ILicenseService)licensing).GetStatusAsync();
            Assert.Equal("Expired", expired.Status);
            Assert.True(expired.IsReadOnly);
        }
    }

    [Fact]
    public async Task LicenseGuard_AllowsReadsAndBlocksWritesInReadOnlyMode()
    {
        var license = (ActiveTestLicenseService)_factory.Services.GetRequiredService<ILicenseService>();
        license.Status = new LicenseStatus("Expired", 0, true, "License has expired");
        try
        {
            Assert.Equal(HttpStatusCode.OK, (await _client.GetAsync("/api/v1/devices")).StatusCode);
            var blocked = await _client.PostAsJsonAsync("/api/v1/devices", NewDevice("Blocked write", "10.10.0.31"));
            Assert.Equal(HttpStatusCode.PaymentRequired, blocked.StatusCode);
            using var json = JsonDocument.Parse(await blocked.Content.ReadAsStringAsync());
            Assert.Equal("LICENSE_EXPIRED", json.RootElement.GetProperty("error").GetString());
            Assert.Equal(0, json.RootElement.GetProperty("daysRemaining").GetInt32());
        }
        finally { license.Status = new LicenseStatus("Active", 365, false, null); }
    }

    [Fact]
    public async Task License_ClockRollbackEnablesReadOnlyMode()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.InstallationStates.Add(new AppInstallationState { Id = 1, LastObservedUtc = DateTimeOffset.UtcNow.AddHours(1) });
        await db.SaveChangesAsync();
        var licensing = scope.ServiceProvider.GetRequiredService<AttendanceSystem.Application.Services.ILicenseManagementService>();
        var status = await ((AttendanceSystem.Application.Licensing.ILicenseService)licensing).GetStatusAsync();
        Assert.Equal("ClockRollback", status.Status);
        Assert.True(status.IsReadOnly);
    }

    [Fact]
    public async Task Outbox_PersistsCommittedPunchAndDispatcherMarksItProcessedWithEventId()
    {
        Guid deviceId;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            deviceId = Guid.NewGuid();
            db.Devices.Add(new AppDevice { Id = deviceId, Name = "Outbox test device", Brand = "hikvision", IpAddress = "10.10.0.20", Port = 8000, Protocol = "isapi", ConfigJson = "{}" });
            db.Employees.Add(new AppEmployee { Id = Guid.NewGuid(), EmpCode = "OUTBOX-1", FullName = "Outbox Test Employee", Status = "active", CreatedAt = DateTime.UtcNow });
            await db.SaveChangesAsync();
            var processor = scope.ServiceProvider.GetRequiredService<IPunchProcessor>();
            await processor.StoreAndProcessAsync(deviceId,
                [new PunchRecord("OUTBOX-1", new DateTimeOffset(DateTime.UtcNow.Date.AddHours(8), TimeSpan.Zero)), new PunchRecord("OUTBOX-1", new DateTimeOffset(DateTime.UtcNow.Date.AddHours(16), TimeSpan.Zero))],
                CancellationToken.None);
        }

        var until = DateTimeOffset.UtcNow.AddSeconds(10);
        List<AppOutboxEvent> events;
        do
        {
            await Task.Delay(100);
            using var scope = _factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            events = await db.OutboxEvents.AsNoTracking().Where(x => x.EventType == "AttendancePunchReceived" || x.EventType == "AttendanceSummaryUpdated").ToListAsync();
        } while (events.Any(x => x.Status != "processed") && DateTimeOffset.UtcNow < until);

        Assert.Equal(3, events.Count);
        Assert.All(events, item => Assert.Equal("processed", item.Status));
        var punchEvent = events.First(x => x.EventType == "AttendancePunchReceived");
        using var payload = JsonDocument.Parse(punchEvent.Payload);
        Assert.Equal(punchEvent.Id, payload.RootElement.GetProperty("eventId").GetGuid());
        Assert.Equal("OUTBOX-1", payload.RootElement.GetProperty("employeeCode").GetString());
    }

    [Fact]
    public async Task ReportPreviews_ReturnJsonPagesForAllSupportedTypes()
    {
        var types = new[] { "daily", "monthly", "late", "absent", "overtime", "access-log", "denied-access", "movement" };
        foreach (var type in types)
        {
            var response = await _client.GetAsync($"/api/v1/reports/{type}/preview?from=2026-01-01&to=2026-01-31&page=1&pageSize=10");
            Assert.True(response.StatusCode == HttpStatusCode.OK, $"{type}: {await response.Content.ReadAsStringAsync()}");
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal(type, json.RootElement.GetProperty("type").GetString());
            Assert.Equal(1, json.RootElement.GetProperty("page").GetInt32());
            Assert.Equal(10, json.RootElement.GetProperty("pageSize").GetInt32());
            Assert.Empty(json.RootElement.GetProperty("rows").EnumerateArray());
            Assert.NotEmpty(json.RootElement.GetProperty("columns").EnumerateArray());
        }
        Assert.Equal(HttpStatusCode.BadRequest, (await _client.GetAsync("/api/v1/reports/daily/preview?from=2026-02-01&to=2026-01-01")).StatusCode);
    }

    [Fact]
    public async Task ReportPreview_UsesServerPaginationAndMonthlyAggregation()
    {
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var employeeA = new AppEmployee { Id = Guid.NewGuid(), EmpCode = "RPT-A", FullName = "Report A", Status = "active", CreatedAt = DateTime.UtcNow };
            var employeeB = new AppEmployee { Id = Guid.NewGuid(), EmpCode = "RPT-B", FullName = "Report B", Status = "active", CreatedAt = DateTime.UtcNow };
            db.Employees.AddRange(employeeA, employeeB);
            db.AttendanceSummaries.AddRange(
                new AppAttendanceSummary { Id = Guid.NewGuid(), EmployeeId = employeeA.Id, Date = new DateOnly(2026, 1, 2), Status = "present", TotalWorkMinutes = 480, LateMinutes = 5 },
                new AppAttendanceSummary { Id = Guid.NewGuid(), EmployeeId = employeeB.Id, Date = new DateOnly(2026, 1, 2), Status = "absent" });
            await db.SaveChangesAsync();
        }
        var first = await _client.GetFromJsonAsync<JsonElement>("/api/v1/reports/daily/preview?from=2026-01-01&to=2026-01-31&page=1&pageSize=1");
        Assert.Equal(2, first.GetProperty("totalRecords").GetInt32());
        Assert.Equal(1, first.GetProperty("rows").GetArrayLength());
        var second = await _client.GetFromJsonAsync<JsonElement>("/api/v1/reports/daily/preview?from=2026-01-01&to=2026-01-31&page=2&pageSize=1");
        Assert.Equal(1, second.GetProperty("rows").GetArrayLength());
        var monthly = await _client.GetFromJsonAsync<JsonElement>("/api/v1/reports/monthly/preview?from=2026-01-01&to=2026-01-31&page=1&pageSize=10");
        Assert.Equal(2, monthly.GetProperty("totalRecords").GetInt32());
    }

    [Fact]
    public async Task CreateDevice_ReturnsCreatedAndLocation()
    {
        var response = await _client.PostAsJsonAsync("/api/v1/devices", NewDevice("Create test device", "10.10.0.11"));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.NotNull(response.Headers.Location);
        var device = await response.Content.ReadFromJsonAsync<DeviceResponse>();
        Assert.NotNull(device);
        Assert.Equal("Create test device", device.Name);
    }

    [Fact]
    public async Task ListDevices_ReturnsCreatedDevice()
    {
        await CreateDeviceAsync("List test device", "10.10.0.12");
        var response = await _client.GetAsync("/api/v1/devices?page=1&pageSize=25");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var page = await response.Content.ReadFromJsonAsync<DevicePage>();
        Assert.NotNull(page);
        Assert.Contains(page.Items, x => x.Name == "List test device");
    }

    [Fact]
    public async Task RetrieveDevice_ReturnsMatchingDevice()
    {
        var created = await CreateDeviceAsync("Retrieve test device", "10.10.0.13");
        var response = await _client.GetAsync($"/api/v1/devices/{created.Id}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var actual = await response.Content.ReadFromJsonAsync<DeviceResponse>();
        Assert.NotNull(actual);
        Assert.Equal(created.Id, actual.Id);
        Assert.Equal(created.Name, actual.Name);
    }

    [Fact]
    public async Task DeleteDevice_ReturnsNoContentAndRemovesDevice()
    {
        var created = await CreateDeviceAsync("Delete test device", "10.10.0.14");
        var response = await _client.DeleteAsync($"/api/v1/devices/{created.Id}");
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync($"/api/v1/devices/{created.Id}")).StatusCode);
    }

    private void SetEnvironment(string key, string value)
    {
        _originalEnvironment[key] = Environment.GetEnvironmentVariable(key);
        Environment.SetEnvironmentVariable(key, value);
    }

    private async Task BootstrapAsync(string username, string password)
    {
        using var scope = _factory.Services.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<AdministratorBootstrapService>();
        await service.BootstrapAsync(new string('s', 48), new string('s', 48), "Test Administrator", username, password);
    }

    private async Task<bool> AttemptBootstrapAsync(string username)
    {
        try { await BootstrapAsync(username, "CorrectHorseBattery9!"); return true; }
        catch (InvalidOperationException) { return false; }
    }

    private async Task<HttpResponseMessage> ImportLicenseAsync(LicenseFile license)
    {
        var content = new MultipartFormDataContent();
        content.Add(new StringContent(JsonSerializer.Serialize(license, LicenseSigner.JsonOptions), Encoding.UTF8, "application/json"), "file", "integration.lic");
        return await _client.PostAsync("/api/v1/license/import", content);
    }

    private LicenseFile CreateSignedLicense(string hwid, DateTime issuedAt, DateTime expiresAt, int graceDays)
    {
        var payload = new LicensePayload(Guid.NewGuid(), hwid, new CustomerInfo("Integration Customer", "customer@example.test"), issuedAt, expiresAt, graceDays, new LicenseFeatures(10, 5, 500, true, true, "standard"));
        var bytes = JsonSerializer.SerializeToUtf8Bytes(payload, LicenseSigner.JsonOptions);
        using var rsa = RSA.Create();
        rsa.ImportFromPem(File.ReadAllText(_privateKeyPath));
        return new LicenseFile("attendance-license-v1", Convert.ToBase64String(bytes), Convert.ToBase64String(rsa.SignData(bytes, HashAlgorithmName.SHA256, RSASignaturePadding.Pss)), "integration-test-key");
    }

    private async Task<DeviceResponse> CreateDeviceAsync(string name, string ip)
    {
        var response = await _client.PostAsJsonAsync("/api/v1/devices", NewDevice(name, ip));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<DeviceResponse>())!;
    }

    private static object NewDevice(string name, string ip) => new
    {
        name,
        brand = "hikvision",
        model = "test",
        ipAddress = ip,
        port = 8000,
        protocol = "isapi"
    };

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _factory.DisposeAsync();
        if (Directory.Exists(_licenseTempDirectory)) Directory.Delete(_licenseTempDirectory, recursive: true);
        foreach (var (key, value) in _originalEnvironment) Environment.SetEnvironmentVariable(key, value);
    }

    private sealed record DeviceResponse(Guid Id, string Name, string Brand, string? Model, string IpAddress, int Port, string Protocol, string Status, DateTime? LastSeenAt);
    private sealed record DevicePage(IReadOnlyList<DeviceResponse> Items, int Total, int Page, int PageSize);
}

internal sealed class ActiveTestLicenseService : ILicenseService
{
    public LicenseStatus Status { get; set; } = new("Active", 365, false, null);
    public Task<LicenseStatus> GetStatusAsync(CancellationToken cancellationToken = default) => Task.FromResult(Status);
}

internal sealed class TestAuthenticationHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var claims = new[] { new Claim("sub", Guid.NewGuid().ToString()), new Claim(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString()), new Claim(ClaimTypes.Name, "integration-admin"), new Claim("role", "admin") };
        var identity = new ClaimsIdentity(claims, Scheme.Name, ClaimTypes.Name, "role");
        var ticket = new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name);
        return Task.FromResult(AuthenticateResult.Success(ticket));
    }
}
