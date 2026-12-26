using System.Net;
using System.IO.Compression;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AttendanceSystem.Application.Licensing;
using AttendanceSystem.Application.Abstractions;
using AttendanceSystem.Application.Common.Network;
using AttendanceSystem.Application.Common.Network.Discovery;
using AttendanceSystem.Application.DeviceDiscovery;
using AttendanceSystem.Infrastructure.Network;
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
using SkiaSharp;
using AttendanceSystem.VendorTool;
using AttendanceSystem.Application.DTOs.Attendance;
using AttendanceSystem.Application.DTOs.Images;
using AttendanceSystem.Application.DTOs.Notifications;
using AttendanceSystem.Application.Services;
using AttendanceSystem.Application.DTOs.MasterData;
using AttendanceSystem.Application.Security;
using AttendanceSystem.Infrastructure.Persistence;
using Testcontainers.PostgreSql;
using Xunit;

namespace AttendanceSystem.IntegrationTests.Api;

public sealed class PostgreSqlFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer? _container;
    private readonly string? _isolatedConnection = Environment.GetEnvironmentVariable("ATTENDANCE_TEST_POSTGRES");
    public PostgreSqlFixture()
    {
        if (string.IsNullOrWhiteSpace(_isolatedConnection))
            _container = new PostgreSqlBuilder()
                .WithImage("postgres:16-alpine")
                .WithDatabase("attendance_test")
                .WithUsername("attendance_test")
                .WithPassword("attendance_test_only")
                .Build();
    }
    public string ConnectionString => string.IsNullOrWhiteSpace(_isolatedConnection) ? _container!.GetConnectionString() : _isolatedConnection;
    public Task InitializeAsync() => string.IsNullOrWhiteSpace(_isolatedConnection) ? _container.StartAsync() : Task.CompletedTask;
    public Task DisposeAsync() => string.IsNullOrWhiteSpace(_isolatedConnection) ? _container.DisposeAsync().AsTask() : Task.CompletedTask;
}

public sealed class DevicesApiTests(PostgreSqlFixture postgres) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    private WebApplicationFactory<Program> _factory = null!;
    private HttpClient _client = null!;
    private readonly Dictionary<string, string?> _originalEnvironment = new();
    private string _privateKeyPath = string.Empty;
    private string _licenseTempDirectory = string.Empty;
    private string _imageTempDirectory = string.Empty;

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
        _imageTempDirectory = Path.Combine(Path.GetTempPath(), $"attendance-image-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_imageTempDirectory);
        SetEnvironment("EmployeePhotoStorage__Path", Path.Combine(_imageTempDirectory, "employee_photos"));
        SetEnvironment("AttendanceSnapshotStorage__Path", Path.Combine(_imageTempDirectory, "attendance_snapshots"));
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
        Assert.False(loginJson.RootElement.TryGetProperty("license", out _));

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

    [Fact]
    public async Task DiscoveryProductionComposition_ResolvesWithoutTestMocks()
    {
        using var scope = _factory.Services.CreateScope();
        Assert.IsType<NetworkInterfaceMonitor>(scope.ServiceProvider.GetRequiredService<INetworkInterfaceMonitor>());
        Assert.Contains(scope.ServiceProvider.GetRequiredService<IEnumerable<IDiscoveryProvider>>(), provider => provider is BoundedNetworkDiscovery);
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IDiscoveryCoordinator>());

        var response = await _client.GetAsync("/api/v1/devices/discovery/interfaces");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var payload = await response.Content.ReadAsStringAsync();
        Assert.StartsWith("[", payload);
    }

    [Fact]
    public async Task Backup_IncludesDatabaseAndEmployeePhotoAssets()
    {
        var created = await _client.PostAsJsonAsync("/api/v1/employees", new
        {
            empCode = $"B-{Guid.NewGuid().ToString("N")[..8]}",
            fullName = "Backup Photo Worker"
        });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using var employeeDocument = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
        var employeeId = employeeDocument.RootElement.GetProperty("id").GetGuid();
        var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAYAAABytg0kAAAABHNCSVQICAgIfAhkiAAAABRJREFUCJlj/M/A8J+BgYGBiQEKAB8XAgK+3Bg8AAAAAElFTkSuQmCC");
        Assert.Equal(HttpStatusCode.Created, (await UploadEmployeePhotoAsync(employeeId, png, "image/png")).StatusCode);

        var backupDirectory = Path.Combine(_imageTempDirectory, "backups");
        Directory.CreateDirectory(backupDirectory);
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var row = await db.Settings.SingleOrDefaultAsync(x => x.Key == "BackupDirectory");
            if (row is null) db.Settings.Add(new AppSetting { Key = "BackupDirectory", Value = backupDirectory, UpdatedAt = DateTimeOffset.UtcNow });
            else { row.Value = backupDirectory; row.UpdatedAt = DateTimeOffset.UtcNow; }
            await db.SaveChangesAsync();
        }
        BackupOutcome outcome;
        using (var scope = _factory.Services.CreateScope())
        {
            var backups = scope.ServiceProvider.GetRequiredService<BackupService>();
            outcome = await backups.RunAsync(default);
        }
        Assert.True(outcome.Succeeded, outcome.Message);
        Assert.NotNull(outcome.Path);
        Assert.True(File.Exists(outcome.Path));
        var assetsPath = outcome.Path + ".assets.zip";
        Assert.True(File.Exists(assetsPath));
        using var archive = ZipFile.OpenRead(assetsPath);
        Assert.Contains(archive.Entries, entry => entry.FullName.StartsWith("employee_photos/", StringComparison.Ordinal));
        var manifestEntry = archive.GetEntry("manifest.json");
        Assert.NotNull(manifestEntry);
        using (var manifestStream = manifestEntry!.Open())
        using (var manifest = JsonDocument.Parse(manifestStream))
        {
            Assert.Equal(Path.GetFileName(outcome.Path), manifest.RootElement.GetProperty("DumpFileName").GetString());
            Assert.Equal(new FileInfo(outcome.Path).Length, manifest.RootElement.GetProperty("DumpBytes").GetInt64());
            await using var dumpStream = File.OpenRead(outcome.Path);
            var expectedHash = Convert.ToHexString(await SHA256.HashDataAsync(dumpStream));
            Assert.Equal(expectedHash, manifest.RootElement.GetProperty("DumpSha256").GetString(), ignoreCase: true);
        }
    }

    [Fact]
    public async Task SnapshotRetention_RemovesExpiredSnapshotsButKeepsEmployeePhotosAndAttendance()
    {
        var created = await _client.PostAsJsonAsync("/api/v1/employees", new
        {
            empCode = $"S-{Guid.NewGuid().ToString("N")[..8]}",
            fullName = "Snapshot Retention Worker"
        });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using var employeeDocument = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
        var employeeId = employeeDocument.RootElement.GetProperty("id").GetGuid();
        using var bitmap = new SKBitmap(4, 4);
        bitmap.Erase(SKColors.Teal);
        using var image = SKImage.FromBitmap(bitmap);
        using var imageData = image.Encode(SKEncodedImageFormat.Png, 90);
        Assert.NotNull(imageData);
        var png = imageData.ToArray();
        var upload = await UploadEmployeePhotoAsync(employeeId, png, "image/png");
        Assert.Equal(HttpStatusCode.Created, upload.StatusCode);
        using var photoDocument = JsonDocument.Parse(await upload.Content.ReadAsStringAsync());
        var photoUrl = photoDocument.RootElement.GetProperty("photoUrl").GetString()!;

        var logId = Guid.NewGuid();
        var snapshotId = Guid.NewGuid();
        var storageKey = $"snapshots/{snapshotId}.jpg";
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.AttendanceLogs.Add(new AppAttendanceLog
            {
                Id = logId, EmployeeId = employeeId, PunchTime = DateTimeOffset.UtcNow,
                VerificationType = "face", Direction = "in", IsProcessed = true,
                EventKey = $"snapshot-test-{snapshotId:N}", CreatedAt = DateTimeOffset.UtcNow
            });
            db.AttendanceSnapshots.Add(new AppAttendanceSnapshot
            {
                Id = snapshotId, AttendanceLogId = logId, EmployeeId = employeeId,
                StorageKey = storageKey, ContentType = "image/jpeg",
                CapturedAt = DateTimeOffset.UtcNow.AddDays(-5), CreatedAt = DateTimeOffset.UtcNow
            });
            await db.SaveChangesAsync();
            var privacy = scope.ServiceProvider.GetRequiredService<IImagePrivacySettingsService>();
            await privacy.SaveAsync(new SaveImagePrivacySettingsRequest { SnapshotCollectionEnabled = false, SnapshotRetentionDays = 1 });
            var snapshotPath = Path.Combine(_imageTempDirectory, "attendance_snapshots", "snapshots");
            Directory.CreateDirectory(snapshotPath);
            await File.WriteAllBytesAsync(Path.Combine(snapshotPath, $"{snapshotId}.jpg"), png);
        }

        using (var scope = _factory.Services.CreateScope())
        {
            var cleanup = scope.ServiceProvider.GetRequiredService<IAttendanceSnapshotService>();
            Assert.True(await cleanup.CleanupExpiredAsync() >= 1);
        }
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.False(await db.AttendanceSnapshots.AnyAsync(x => x.Id == snapshotId));
            Assert.True(await db.AttendanceLogs.AnyAsync(x => x.Id == logId));
            Assert.True(await db.Employees.AnyAsync(x => x.Id == employeeId && x.PhotoStorageKey != null));
        }
        Assert.False(File.Exists(Path.Combine(_imageTempDirectory, "attendance_snapshots", storageKey)));
        Assert.Equal(HttpStatusCode.OK, (await _client.GetAsync(photoUrl)).StatusCode);
    }

    [Fact]
    public async Task Notifications_PersistPerUserReadStateAndUseOutbox()
    {
        var userId = Guid.NewGuid();
        var otherUserId = Guid.NewGuid();
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.Users.AddRange(
                new AppUser { Id = userId, Username = $"notify-{userId:N}", PasswordHash = "x", Role = "admin", FullName = "Notify Admin", IsActive = true, CreatedAt = DateTime.UtcNow },
                new AppUser { Id = otherUserId, Username = $"notify-{otherUserId:N}", PasswordHash = "x", Role = "admin", FullName = "Other Admin", IsActive = true, CreatedAt = DateTime.UtcNow });
            await db.SaveChangesAsync();
        }
        var device = await CreateDeviceAsync($"Notification device {Guid.NewGuid():N}", "192.168.1.88");
        using (var scope = _factory.Services.CreateScope())
        {
            var service = scope.ServiceProvider.GetRequiredService<IDeviceNotificationService>();
            var request = new DeviceNotificationCreate(NotificationCategories.DeviceDisconnected, "warning",
                "Device disconnected", "Device is no longer reachable.", device.Id, device.Name, DedupKey: $"test-{device.Id}", DedupWindow: TimeSpan.FromMinutes(10));
            Assert.NotNull(await service.CreateAsync(request));
            Assert.Null(await service.CreateAsync(request));
        }
        using var adminClient = _factory.CreateClient();
        adminClient.DefaultRequestHeaders.Add("X-Test-User", userId.ToString());
        using var otherClient = _factory.CreateClient();
        otherClient.DefaultRequestHeaders.Add("X-Test-User", otherUserId.ToString());

        using var pageDocument = JsonDocument.Parse(await (await adminClient.GetAsync($"/api/v1/notifications?deviceId={device.Id}")).Content.ReadAsStringAsync());
        Assert.Equal(1, pageDocument.RootElement.GetProperty("total").GetInt32());
        Assert.Equal(1, pageDocument.RootElement.GetProperty("unreadCount").GetInt32());
        var notificationId = pageDocument.RootElement.GetProperty("items")[0].GetProperty("id").GetGuid();
        Assert.False(pageDocument.RootElement.GetProperty("items")[0].GetProperty("isRead").GetBoolean());

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var processed = false;
            for (var attempt = 0; attempt < 40 && !processed; attempt++)
            {
                processed = await db.OutboxEvents.AnyAsync(x => x.EventType == "DeviceNotificationCreated" && x.Status == "processed");
                if (!processed) await Task.Delay(250);
            }
            Assert.True(processed, "Notification outbox event was not dispatched by the API process.");
        }

        Assert.Equal(HttpStatusCode.NoContent, (await adminClient.PostAsync($"/api/v1/notifications/{notificationId}/read", null)).StatusCode);
        using var adminPage = JsonDocument.Parse(await (await adminClient.GetAsync($"/api/v1/notifications?deviceId={device.Id}")).Content.ReadAsStringAsync());
        Assert.Equal(0, adminPage.RootElement.GetProperty("unreadCount").GetInt32());
        using var otherPage = JsonDocument.Parse(await (await otherClient.GetAsync($"/api/v1/notifications?deviceId={device.Id}")).Content.ReadAsStringAsync());
        Assert.Equal(1, otherPage.RootElement.GetProperty("unreadCount").GetInt32());

        using var otherCount = JsonDocument.Parse(await (await otherClient.GetAsync("/api/v1/notifications/unread-count")).Content.ReadAsStringAsync());
        var beforeAll = otherCount.RootElement.GetProperty("count").GetInt32();
        using var markAllDocument = JsonDocument.Parse(await (await otherClient.PostAsync($"/api/v1/notifications/read-all?deviceId={device.Id}", null)).Content.ReadAsStringAsync());
        Assert.True(markAllDocument.RootElement.GetProperty("marked").GetInt32() >= 1);
        using var otherCountAfter = JsonDocument.Parse(await (await otherClient.GetAsync("/api/v1/notifications/unread-count")).Content.ReadAsStringAsync());
        Assert.True(otherCountAfter.RootElement.GetProperty("count").GetInt32() < beforeAll);
    }

    [Fact]
    public async Task Notifications_RequireAuthentication()
    {
        using var anonymousFactory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder => builder.UseEnvironment("Testing"));
        using var anonymous = anonymousFactory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/v1/notifications")).StatusCode);
    }

    [Fact]
    public async Task EmployeePhoto_EnforcesRoleAuthorization()
    {
        var created = await _client.PostAsJsonAsync("/api/v1/employees", new
        {
            empCode = $"R-{Guid.NewGuid().ToString("N")[..8]}",
            fullName = "Role Photo Worker"
        });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using var employeeDocument = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
        var employeeId = employeeDocument.RootElement.GetProperty("id").GetGuid();
        using var bitmap = new SKBitmap(4, 4);
        bitmap.Erase(SKColors.Teal);
        using var image = SKImage.FromBitmap(bitmap);
        using var imageData = image.Encode(SKEncodedImageFormat.Png, 90);
        Assert.NotNull(imageData);
        var png = imageData.ToArray();
        // Match the production-generated storage key; authorization is the subject of this test.
        var photoFileName = $"{Guid.NewGuid()}.png";
        var storageKey = $"{employeeId}/{photoFileName}";
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var employee = await db.Employees.SingleAsync(x => x.Id == employeeId);
            employee.PhotoStorageKey = storageKey;
            employee.PhotoContentType = "image/png";
            employee.PhotoSizeBytes = png.Length;
            await db.SaveChangesAsync();
        }
        var photoPath = Path.Combine(_imageTempDirectory, "employee_photos", employeeId.ToString(), photoFileName);
        Directory.CreateDirectory(Path.GetDirectoryName(photoPath)!);
        await File.WriteAllBytesAsync(photoPath, png);
        var photoUrl = $"/api/v1/employees/{employeeId}/photo/{storageKey}";

        using var noAccess = _factory.CreateClient();
        noAccess.DefaultRequestHeaders.Add("X-Test-Role", "user");
        Assert.Equal(HttpStatusCode.Forbidden, (await noAccess.GetAsync(photoUrl)).StatusCode);

        using var guard = _factory.CreateClient();
        guard.DefaultRequestHeaders.Add("X-Test-Role", "user");
        guard.DefaultRequestHeaders.Add("X-Test-Permissions", "attendance.daily.view");
        Assert.Equal(HttpStatusCode.OK, (await guard.GetAsync(photoUrl)).StatusCode);
        using var guardForm = PhotoForm(png, "image/png");
        var guardUpload = await guard.PostAsync($"/api/v1/employees/{employeeId}/photo", guardForm);
        Assert.Equal(HttpStatusCode.Forbidden, guardUpload.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await guard.DeleteAsync($"/api/v1/employees/{employeeId}/photo")).StatusCode);

        using var editor = _factory.CreateClient();
        editor.DefaultRequestHeaders.Add("X-Test-Role", "user");
        editor.DefaultRequestHeaders.Add("X-Test-Permissions", "employees.view,employees.edit");
        Assert.Equal(HttpStatusCode.OK, (await editor.GetAsync(photoUrl)).StatusCode);
        using var editForm = PhotoForm(png, "image/png");
        var editUpload = await editor.PostAsync($"/api/v1/employees/{employeeId}/photo", editForm);
        Assert.Equal(HttpStatusCode.Created, editUpload.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await editor.DeleteAsync($"/api/v1/employees/{employeeId}/photo")).StatusCode);
    }

    [Fact]
    public async Task EmployeePhoto_AcceptsDecodedJpegPngAndWebp()
    {
        var created = await _client.PostAsJsonAsync("/api/v1/employees", new
        {
            empCode = $"F-{Guid.NewGuid().ToString("N")[..8]}",
            fullName = "Format Photo Worker"
        });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using var employeeDocument = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
        var employeeId = employeeDocument.RootElement.GetProperty("id").GetGuid();
        byte[] Encode(SKEncodedImageFormat format)
        {
            using var bitmap = new SKBitmap(4, 4);
            bitmap.Erase(SKColors.Teal);
            using var image = SKImage.FromBitmap(bitmap);
            using var data = image.Encode(format, 90);
            Assert.NotNull(data);
            return data.ToArray();
        }
        foreach (var (format, contentType) in new[]
        {
            (SKEncodedImageFormat.Png, "image/png"),
            (SKEncodedImageFormat.Jpeg, "image/jpeg"),
            (SKEncodedImageFormat.Webp, "image/webp")
        })
        {
            var response = await UploadEmployeePhotoAsync(employeeId, Encode(format), contentType);
            Assert.True(response.IsSuccessStatusCode, $"Upload failed for {contentType}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        }
    }

    [Fact]
    public async Task EmployeePhoto_RejectsMalformedAndOversizedImages()
    {
        var created = await _client.PostAsJsonAsync("/api/v1/employees", new
        {
            empCode = $"X-{Guid.NewGuid().ToString("N")[..8]}",
            fullName = "Malformed Photo Worker"
        });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using var employeeDocument = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
        var employeeId = employeeDocument.RootElement.GetProperty("id").GetGuid();

        var malformed = await UploadEmployeePhotoAsync(employeeId, new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 }, "image/png");
        Assert.Equal(HttpStatusCode.BadRequest, malformed.StatusCode);
        var oversized = await UploadEmployeePhotoAsync(employeeId, new byte[5 * 1024 * 1024 + 1], "image/png");
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, oversized.StatusCode);
    }

    [Fact]
    public async Task EmployeePhoto_UploadRetrieveReplaceAndRemove()
    {
        var created = await _client.PostAsJsonAsync("/api/v1/employees", new
        {
            empCode = $"P-{Guid.NewGuid().ToString("N")[..8]}",
            fullName = "Photo Worker"
        });
        // Create exactly one employee and keep its identifier.
        if (created.StatusCode != HttpStatusCode.Created)
        {
            var body = await created.Content.ReadAsStringAsync();
            Assert.Fail($"Employee creation failed: {(int)created.StatusCode} {body}");
        }
        using var employeeDocument = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
        var employeeId = employeeDocument.RootElement.GetProperty("id").GetGuid();
        var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAYAAABytg0kAAAABHNCSVQICAgIfAhkiAAAABRJREFUCJlj/M/A8J+BgYGBiQEKAB8XAgK+3Bg8AAAAAElFTkSuQmCC");

        var upload = await UploadEmployeePhotoAsync(employeeId, png, "image/png");
        Assert.Equal(HttpStatusCode.Created, upload.StatusCode);
        using var photoDocument = JsonDocument.Parse(await upload.Content.ReadAsStringAsync());
        var photoUrl = photoDocument.RootElement.GetProperty("photoUrl").GetString();
        Assert.False(string.IsNullOrWhiteSpace(photoUrl));

        var retrieval = await _client.GetAsync(photoUrl);
        Assert.Equal(HttpStatusCode.OK, retrieval.StatusCode);
        Assert.Equal("image/png", retrieval.Content.Headers.ContentType?.MediaType);
        Assert.Equal(png, await retrieval.Content.ReadAsByteArrayAsync());

        var replacement = await UploadEmployeePhotoAsync(employeeId, png, "image/png");
        Assert.Equal(HttpStatusCode.Created, replacement.StatusCode);
        using var replacementDocument = JsonDocument.Parse(await replacement.Content.ReadAsStringAsync());
        var replacementUrl = replacementDocument.RootElement.GetProperty("photoUrl").GetString();
        Assert.NotEqual(photoUrl, replacementUrl);

        var removal = await _client.DeleteAsync($"/api/v1/employees/{employeeId}/photo");
        Assert.Equal(HttpStatusCode.NoContent, removal.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync(replacementUrl)).StatusCode);
    }

    [Fact]
    public async Task EmployeePhoto_RequiresAuthentication()
    {
        var created = await _client.PostAsJsonAsync("/api/v1/employees", new
        {
            empCode = $"A-{Guid.NewGuid().ToString("N")[..8]}",
            fullName = "Anonymous Photo Worker"
        });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using var employeeDocument = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
        var employeeId = employeeDocument.RootElement.GetProperty("id").GetGuid();
        var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAYAAABytg0kAAAABHNCSVQICAgIfAhkiAAAABRJREFUCJlj/M/A8J+BgYGBiQEKAB8XAgK+3Bg8AAAAAElFTkSuQmCC");
        var upload = await UploadEmployeePhotoAsync(employeeId, png, "image/png");
        Assert.Equal(HttpStatusCode.Created, upload.StatusCode);
        using var photoDocument = JsonDocument.Parse(await upload.Content.ReadAsStringAsync());
        var photoUrl = photoDocument.RootElement.GetProperty("photoUrl").GetString();

        using var anonymousFactory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder => builder.UseEnvironment("Testing"));
        using var anonymous = anonymousFactory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(photoUrl)).StatusCode);
    }

    [Fact]
    public async Task Rbac_UserIsDeniedUnassignedPermissions_AndAllowedExplicitPermissions()
    {
        using var anonymousFactory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder => builder.UseEnvironment("Testing"));
        using var anonymous = anonymousFactory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/v1/employees")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/v1/license/access-state")).StatusCode);

        using var user = _factory.CreateClient();
        user.DefaultRequestHeaders.Add("X-Test-Role", "user");
        Assert.Equal(HttpStatusCode.Forbidden, (await user.GetAsync("/api/v1/employees")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await user.GetAsync("/api/v1/license/status")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await user.GetAsync("/api/v1/public/license")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await user.GetAsync("/api/v1/public/onboarding")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await user.GetAsync("/api/v1/reports/daily/preview?from=2026-01-01&to=2026-01-01")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await user.GetAsync("/api/v1/notifications")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await user.GetAsync("/api/v1/users")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await user.GetAsync("/api/v1/settings")).StatusCode);

        var access = await user.GetAsync("/api/v1/license/access-state");
        Assert.Equal(HttpStatusCode.OK, access.StatusCode);
        var accessBody = await access.Content.ReadAsStringAsync();
        Assert.DoesNotContain("daysRemaining", accessBody);
        Assert.DoesNotContain("expiresAt", accessBody);
        Assert.DoesNotContain("status", accessBody);

        Assert.Equal(HttpStatusCode.Forbidden, (await user.PostAsJsonAsync("/api/v1/public/onboarding/activate", new { credential = "not-real", requestId = Guid.NewGuid() })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await user.PostAsJsonAsync("/api/v1/license/renew", new { credential = "not-real", requestId = Guid.NewGuid() })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await user.PostAsJsonAsync("/api/v1/license/renewal-request", new { customerName = "Test", notes = "No" })).StatusCode);

        user.DefaultRequestHeaders.Add("X-Test-Permissions", "employees.view,reports.view,reports.export,live.view,devices.view");
        Assert.Equal(HttpStatusCode.OK, (await user.GetAsync("/api/v1/employees")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await user.PostAsJsonAsync("/api/v1/employees", new { empCode = $"RBAC-{Guid.NewGuid():N}", fullName = "Denied Create" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await user.GetAsync("/api/v1/reports/daily/preview?from=2026-01-01&to=2026-01-01")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await user.GetAsync("/api/v1/reports/daily?from=2026-01-01&to=2026-01-01&format=xlsx")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await user.GetAsync("/api/v1/attendance/logs?page=1&pageSize=5")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await user.GetAsync("/api/v1/doors")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await user.GetAsync("/api/v1/device-control/dashboard")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await user.PostAsync($"/api/v1/device-control/devices/{Guid.NewGuid()}/sync", null)).StatusCode);

        user.DefaultRequestHeaders.Remove("X-Test-Permissions");
        user.DefaultRequestHeaders.Add("X-Test-Permissions", "devices.sync");
        Assert.NotEqual(HttpStatusCode.Forbidden, (await user.PostAsync($"/api/v1/device-control/devices/{Guid.NewGuid()}/sync", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await user.GetAsync("/api/v1/employees")).StatusCode);
    }

    [Fact]
    public async Task Rbac_AdminLicenseVisibility_AndMinimalUserAccessState()
    {
        var adminStatus = await _client.GetAsync("/api/v1/license/status");
        Assert.Equal(HttpStatusCode.OK, adminStatus.StatusCode);
        Assert.Contains("daysRemaining", await adminStatus.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.OK, (await _client.GetAsync("/api/v1/public/license")).StatusCode);

        using var user = _factory.CreateClient();
        user.DefaultRequestHeaders.Add("X-Test-Role", "user");
        Assert.Equal(HttpStatusCode.Forbidden, (await user.GetAsync("/api/v1/license/status")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await user.GetAsync("/api/v1/license/hwid")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await user.GetAsync("/api/v1/license/history")).StatusCode);
        var publicLicense = await user.GetAsync("/api/v1/public/license");
        Assert.Equal(HttpStatusCode.Forbidden, publicLicense.StatusCode);
        var body = await publicLicense.Content.ReadAsStringAsync();
        Assert.DoesNotContain("daysRemaining", body);
        Assert.DoesNotContain("expiresAt", body);
    }

    [Fact]
    public async Task Rbac_LoginReturnsPermissions_WithoutLicensingState()
    {
        using var scope = _factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<IUserService>();
        var username = $"rbac-login-{Guid.NewGuid():N}"[..24];
        var created = await users.CreateAsync(new CreateUserRequest
        {
            Username = username, FullName = "RBAC Login User", Role = "user", Password = "CorrectHorse9!",
            Permissions = [AppPermissions.EmployeesView, AppPermissions.ReportsView]
        }, default);
        Assert.True(created.IsSuccess);

        var response = await _client.PostAsJsonAsync("/api/v1/auth/login", new { username, password = "CorrectHorse9!" });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.False(json.RootElement.TryGetProperty("license", out _));
        var permissions = json.RootElement.GetProperty("user").GetProperty("permissions").EnumerateArray().Select(x => x.GetString()).ToArray();
        Assert.Equal(new[] { AppPermissions.EmployeesView, AppPermissions.ReportsView }, permissions);
    }

    [Fact]
    public async Task Snapshot_RequiresAttendanceSnapshotPermission()
    {
        var snapshotId = Guid.NewGuid();
        var logId = Guid.NewGuid();
        var storageKey = snapshotId.ToString("N") + ".jpg";
        var snapshotPath = Path.Combine(_imageTempDirectory, "attendance_snapshots", storageKey);
        Directory.CreateDirectory(Path.GetDirectoryName(snapshotPath)!);
        await File.WriteAllBytesAsync(snapshotPath, [1, 2, 3, 4]);
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.AttendanceLogs.Add(new AppAttendanceLog
            {
                Id = logId, PunchTime = DateTimeOffset.UtcNow, VerificationType = "face", Direction = "in",
                IsProcessed = true, EventKey = $"rbac-snapshot-{Guid.NewGuid():N}", CreatedAt = DateTimeOffset.UtcNow
            });
            db.AttendanceSnapshots.Add(new AppAttendanceSnapshot
            {
                Id = snapshotId, AttendanceLogId = logId, StorageKey = storageKey, ContentType = "image/jpeg",
                CapturedAt = DateTimeOffset.UtcNow, CreatedAt = DateTimeOffset.UtcNow
            });
            await db.SaveChangesAsync();
        }

        using var user = _factory.CreateClient();
        user.DefaultRequestHeaders.Add("X-Test-Role", "user");
        Assert.Equal(HttpStatusCode.Forbidden, (await user.GetAsync($"/api/v1/image-privacy/snapshots/{snapshotId}")).StatusCode);
        user.DefaultRequestHeaders.Add("X-Test-Permissions", "attendance.snapshots.view");
        var snapshot = await user.GetAsync($"/api/v1/image-privacy/snapshots/{snapshotId}");
        Assert.Equal(HttpStatusCode.OK, snapshot.StatusCode);
        Assert.Equal("image/jpeg", snapshot.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task RealJwt_PermissionChangeInvalidatesTheStaleToken()
    {
        using var scope = _factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<IUserService>();
        var username = $"jwt-user-{Guid.NewGuid():N}"[..24];
        var created = await users.CreateAsync(new CreateUserRequest
        {
            Username = username, FullName = "JWT User", Role = "user", Password = "CorrectHorse9!",
            Permissions = [AppPermissions.EmployeesView]
        }, default);
        Assert.True(created.IsSuccess);

        using var realFactory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder => builder.UseEnvironment("Testing"));
        using var realClient = realFactory.CreateClient();
        var login = await realClient.PostAsJsonAsync("/api/v1/auth/login", new { username, password = "CorrectHorse9!" });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        using var loginJson = JsonDocument.Parse(await login.Content.ReadAsStringAsync());
        var token = loginJson.RootElement.GetProperty("token").GetString();
        Assert.False(string.IsNullOrWhiteSpace(token));
        realClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        Assert.Equal(HttpStatusCode.OK, (await realClient.GetAsync("/api/v1/auth/me")).StatusCode);

        using var updateScope = _factory.Services.CreateScope();
        var updater = updateScope.ServiceProvider.GetRequiredService<IUserService>();
        var update = await updater.UpdateAsync(created.Value!.Id, new UpdateUserRequest
        {
            FullName = "JWT User", Role = "user", IsActive = true, Permissions = [AppPermissions.ReportsView]
        }, default);
        Assert.True(update.IsSuccess);
        Assert.Equal(HttpStatusCode.Unauthorized, (await realClient.GetAsync("/api/v1/auth/me")).StatusCode);
    }

    private async Task<HttpResponseMessage> UploadEmployeePhotoAsync(Guid employeeId, byte[] bytes, string contentType)
    {
        using var content = PhotoForm(bytes, contentType);
        return await _client.PostAsync($"/api/v1/employees/{employeeId}/photo", content);
    }

    private static MultipartFormDataContent PhotoForm(byte[] bytes, string contentType)
    {
        var content = new MultipartFormDataContent();
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        content.Add(file, "file", "photo.png");
        return content;
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _factory.DisposeAsync();
        if (Directory.Exists(_licenseTempDirectory)) Directory.Delete(_licenseTempDirectory, recursive: true);
        if (Directory.Exists(_imageTempDirectory)) Directory.Delete(_imageTempDirectory, recursive: true);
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
        var header = Request.Headers["X-Test-User"].ToString();
        var userId = Guid.TryParse(header, out var parsed) ? parsed : Guid.NewGuid();
        var role = Request.Headers["X-Test-Role"].ToString();
        if (string.IsNullOrWhiteSpace(role)) role = "admin";
        var permissions = Request.Headers["X-Test-Permissions"].ToString()
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var claims = new List<Claim> { new("sub", userId.ToString()), new(ClaimTypes.NameIdentifier, userId.ToString()), new(ClaimTypes.Name, $"integration-{role}"), new("role", role) };
        claims.AddRange(permissions.Select(permission => new Claim("perm", permission)));
        var identity = new ClaimsIdentity(claims, Scheme.Name, ClaimTypes.Name, "role");
        var ticket = new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name);
        return Task.FromResult(AuthenticateResult.Success(ticket));
    }
}
