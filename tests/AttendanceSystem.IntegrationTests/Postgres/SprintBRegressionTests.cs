using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AttendanceSystem.Application.DTOs.Attendance;
using AttendanceSystem.Application.DTOs.Devices;
using AttendanceSystem.Application.DTOs.MasterData;
using AttendanceSystem.Application.Licensing;
using AttendanceSystem.Application.Settings;
using AttendanceSystem.Application.Time;
using AttendanceSystem.DAL;
using AttendanceSystem.Infrastructure.Licensing;
using AttendanceSystem.Infrastructure.Persistence;
using AttendanceSystem.Infrastructure.Security;
using AttendanceSystem.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace AttendanceSystem.IntegrationTests.Postgres;

public sealed class SprintBFixture : IAsyncLifetime
{
    public string? ConnectionString { get; } = Environment.GetEnvironmentVariable("ATTENDANCE_TEST_DB");
    public bool Available => !string.IsNullOrWhiteSpace(ConnectionString);
    public async Task InitializeAsync()
    {
        if (!Available) return;
        await using var db = NewContext();
        await db.Database.MigrateAsync();
    }
    public Task DisposeAsync() => Task.CompletedTask;
    public bool Enabled => Available;
    public AppDbContext NewContext() => new(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(ConnectionString).Options);
}

public sealed class SprintBRegressionTests(SprintBFixture fixture) : IClassFixture<SprintBFixture>
{
    private static readonly Guid DeviceId = Guid.NewGuid();

    private (EmployeeService Employees, DeviceService Devices, AttendanceService Attendance, PunchProcessor Processor, AppDbContext Db)
        Build(AppDbContext db)
    {
        var audit = new NullAudit();
        var settings = new StubSettings();
        var zone = new FixedZone();
        var protector = new DeviceCredentialProtector(Path.Combine(Path.GetTempPath(), $"sprintb-{Guid.NewGuid():N}", "key.dat"));
        var resolver = new DeviceCredentialResolver(protector, NullLogger<DeviceCredentialResolver>.Instance);
        var factory = new DeviceDriverFactory(NullLoggerFactory.Instance);
        var processor = new PunchProcessor(db, zone, settings);
        var ingestion = new DoorEventIngestionService(db, NullLogger<DoorEventIngestionService>.Instance);
        var notifications = new DeviceNotificationService(db);
        var sync = new DeviceSyncService(db, new NullConnectionManager(), resolver, processor, ingestion,
            new AllowAllLicense(), settings, new NullRealtimeNotifier(), notifications, NullLogger<DeviceSyncService>.Instance);
        var employees = new EmployeeService(db, audit, factory, settings, resolver, NullLogger<EmployeeService>.Instance, new NullPhotoStorage());
        var devices = new DeviceService(db, factory, protector, resolver, new AllowAllLicense(), new AllowLocalNetwork(),
            sync, NullLogger<DeviceService>.Instance);
        var attendance = new AttendanceService(db, processor, audit, zone, NullLogger<AttendanceService>.Instance);
        return (employees, devices, attendance, processor, db);
    }

    [Fact(Timeout = 60000)]
    public async Task EmployeeCrud_FilteringPaginationAndOptionalRelationships()
    {
        if (!fixture.Enabled) return;
        await using var db = fixture.NewContext();
        var (employees, _, _, _, _) = Build(db);
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var department = new AppDepartment { Id = Guid.NewGuid(), Name = $"Dept {suffix}" };
        var shift = new AppShift { Id = Guid.NewGuid(), Name = $"Shift {suffix}", StartTime = new TimeOnly(9, 0), EndTime = new TimeOnly(17, 0) };
        var policy = new AppPunchPolicy { Id = Guid.NewGuid(), Name = $"Policy {suffix}", Type = "two_punch", IsDefault = false };
        db.Departments.Add(department); db.Shifts.Add(shift); db.PunchPolicies.Add(policy); await db.SaveChangesAsync();

        var first = await employees.CreateAsync(new AttendanceSystem.Application.DTOs.Employees.CreateEmployeeRequest { EmpCode = $"A-{suffix}", FullName = "Alpha Worker" }, default);
        var second = await employees.CreateAsync(new AttendanceSystem.Application.DTOs.Employees.CreateEmployeeRequest
        {
            EmpCode = $"B-{suffix}", FullName = "Beta Worker", DepartmentId = department.Id, ShiftId = shift.Id, PunchPolicyId = policy.Id
        }, default);
        Assert.True(first.IsSuccess && second.IsSuccess);
        Assert.Null(first.Value!.DepartmentName);
        Assert.Equal(department.Name, second.Value!.DepartmentName);
        Assert.Equal(shift.Name, second.Value.ShiftName);
        Assert.Equal(policy.Name, second.Value.PunchPolicyName);

        var listed = await employees.ListAsync(1, 10, null, null, null, suffix, default);
        Assert.Equal(2, listed.Total);
        var updated = await employees.UpdateAsync(second.Value.Id, new AttendanceSystem.Application.DTOs.Employees.UpdateEmployeeRequest { FullName = "Beta Updated" }, default);
        Assert.True(updated.IsSuccess);
        Assert.Equal("Beta Updated", (await employees.GetAsync(second.Value.Id, default))!.FullName);
        var page = await employees.ListAsync(1, 1, null, null, null, suffix, default);
        Assert.Single(page.Items);
        Assert.Equal(2, page.Total);
        Assert.Equal(first.Value.Id, page.Items.Single().Id);
        var descending = await employees.ListAsync(1, 1, null, null, null, suffix, default, "name-desc");
        Assert.Equal(second.Value.Id, descending.Items.Single().Id);
        var secondPage = await employees.ListAsync(2, 1, null, null, null, suffix, default, "name-desc");
        Assert.Equal(first.Value.Id, secondPage.Items.Single().Id);
        var byCode = await employees.ListAsync(1, 1, null, null, null, suffix, default, "code");
        Assert.Equal(first.Value.Id, byCode.Items.Single().Id);
        await employees.DeleteAsync(second.Value.Id, default);
        Assert.Equal("inactive", (await employees.GetAsync(second.Value.Id, default))!.Status);
    }

    [Fact(Timeout = 60000)]
    public async Task DeviceCrud_EncryptsCredentialsAndRedactsDto()
    {
        if (!fixture.Enabled) return;
        await using var db = fixture.NewContext();
        var (_, devices, _, _, _) = Build(db);
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var created = await devices.CreateAsync(new CreateDeviceRequest
        {
            Name = $"Reader {suffix}", Brand = "hikvision", IpAddress = "10.10.20.30", Port = Random.Shared.Next(20000, 60000),
            Protocol = "http", TimeZone = "Asia/Karachi",
            Credentials = new DeviceCredentialsRequest { Username = "admin", Password = $"Secret-{suffix}" }
        }, default);
        Assert.True(created.IsSuccess, created.Error);
        var entity = await db.Devices.SingleAsync(x => x.Id == created.Value!.Id);
        Assert.NotNull(entity.CredentialsEncrypted);
        Assert.DoesNotContain($"Secret-{suffix}", entity.CredentialsEncrypted!);
        Assert.True(created.Value!.HasStoredCredentials);
        Assert.DoesNotContain("Secret", JsonSerializer.Serialize(created.Value!));

        var listed = await devices.ListAsync(1, 10, null, null, suffix, default);
        Assert.Contains(listed.Items, x => x.Id == entity.Id);
        var updated = await devices.UpdateAsync(entity.Id, new UpdateDeviceRequest
        {
            Name = $"Reader {suffix} edited", Brand = "hikvision", IpAddress = "10.10.20.31",
            Port = entity.Port is > 0 and <= 65535 ? entity.Port : 8080, Protocol = "http", IsEnabled = true
        }, default);
        Assert.True(updated.IsSuccess, updated.Error);
        Assert.Equal("10.10.20.31", (await devices.GetAsync(entity.Id, default))!.IpAddress);
    }

    [Fact(Timeout = 90000)]
    public async Task DailyAndMonthlyAttendance_PopulatedTotalsAndFilters()
    {
        if (!fixture.Enabled) return;
        await using var db = fixture.NewContext();
        var (employees, _, attendance, processor, _) = Build(db);
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var department = new AppDepartment { Id = Guid.NewGuid(), Name = $"Att Dept {suffix}" };
        var shift = new AppShift { Id = Guid.NewGuid(), Name = $"Att Shift {suffix}", StartTime = new TimeOnly(9, 0), EndTime = new TimeOnly(17, 0), GraceMinutes = 0 };
        var policy = new AppPunchPolicy { Id = Guid.NewGuid(), Name = $"Att Policy {suffix}", Type = "two_punch", IsDefault = true, DuplicateWindowSec = 60, IncompleteHandling = "mark_incomplete" };
        db.Departments.Add(department); db.Shifts.Add(shift); db.PunchPolicies.Add(policy); await db.SaveChangesAsync();
        var employee = await employees.CreateAsync(new AttendanceSystem.Application.DTOs.Employees.CreateEmployeeRequest
        {
            EmpCode = $"ATT-{suffix}", FullName = "Attendance Worker", DepartmentId = department.Id, ShiftId = shift.Id
        }, default);
        Assert.True(employee.IsSuccess, employee.Error);
        var date = new DateOnly(2026, 2, 3); // Tuesday
        var device = new AppDevice { Id = Guid.NewGuid(), Name = $"Att Device {suffix}", Brand = "hikvision", IpAddress = "10.30.40.50", Port = Random.Shared.Next(20000, 60000), Protocol = "http" };
        db.Devices.Add(device); await db.SaveChangesAsync();
        var zone = TimeZoneInfo.FindSystemTimeZoneById("Asia/Karachi");
        var start = AttendanceSystem.Infrastructure.Time.TimeZoneResolver.LocalToUtc(zone, date, new TimeOnly(9, 10));
        var end = AttendanceSystem.Infrastructure.Time.TimeZoneResolver.LocalToUtc(zone, date, new TimeOnly(18, 0));
        db.AttendanceLogs.AddRange(new AppAttendanceLog { Id = Guid.NewGuid(), EmployeeId = employee.Value!.Id, DeviceId = device.Id, PunchTime = start, VerificationType = "fingerprint", Direction = "in", EventKey = $"evt-{suffix}-1" },
            new AppAttendanceLog { Id = Guid.NewGuid(), EmployeeId = employee.Value.Id, DeviceId = device.Id, PunchTime = end, VerificationType = "fingerprint", Direction = "out", EventKey = $"evt-{suffix}-2" });
        await db.SaveChangesAsync();
        await processor.ProcessRangeAsync(date, date, employee.Value.Id, default);

        var daily = await attendance.GetDailyAsync(date, null, null, employee.Value.Id, 1, 10, default);
        Assert.Single(daily.Items);
        var row = daily.Items[0];
        Assert.Equal(530, row.WorkMinutes);
        Assert.Equal(10, row.LateMinutes);
        Assert.Equal(50, row.OvertimeMinutes);
        Assert.Equal(0, row.EarlyOutMinutes);
        Assert.Equal(department.Name, row.Department);
        var filtered = await attendance.GetDailyAsync(date, department.Id, null, null, 1, 10, default);
        Assert.Contains(filtered.Items, x => x.EmployeeId == employee.Value.Id);
        var empty = await attendance.GetDailyAsync(date.AddDays(1), null, null, null, 1, 10, default);
        Assert.Empty(empty.Items);
        var monthly = await attendance.GetMonthlyAsync(date.Year, date.Month, null, employee.Value.Id, default);
        var monthRow = Assert.Single(monthly.Rows);
        Assert.Equal(530, monthRow.WorkMinutes);
        Assert.Equal(50, monthRow.OvertimeMinutes);
        Assert.Equal(1, monthRow.LateDays);

        // A just-after-local-midnight punch on the next local date is still that local date, not the prior UTC date.
        var edgeDate = date.AddDays(1);
        var edgeId = Guid.NewGuid();
        db.AttendanceLogs.Add(new AppAttendanceLog
        {
            Id = edgeId, EmployeeId = employee.Value.Id, DeviceId = device.Id,
            PunchTime = AttendanceSystem.Infrastructure.Time.TimeZoneResolver.LocalToUtc(zone, edgeDate, new TimeOnly(0, 5)),
            VerificationType = "fingerprint", Direction = "in", EventKey = $"evt-{suffix}-edge"
        });
        await db.SaveChangesAsync();
        var edgeLogs = await attendance.GetLogsAsync(edgeDate, null, null, employee.Value.Id, null, 1, 10, default);
        Assert.Contains(edgeLogs.Items, x => x.Id == edgeId);
    }

    [Fact(Timeout = 60000)]
    public async Task QuarantineMapping_IsIdempotentAndPreventsDuplicates()
    {
        if (!fixture.Enabled) return;
        await using var db = fixture.NewContext();
        var (employees, _, attendance, _, _) = Build(db);
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var shift = new AppShift { Id = Guid.NewGuid(), Name = $"Q Shift {suffix}", StartTime = new TimeOnly(9, 0), EndTime = new TimeOnly(17, 0) };
        db.Shifts.Add(shift); await db.SaveChangesAsync();
        var employee = await employees.CreateAsync(new AttendanceSystem.Application.DTOs.Employees.CreateEmployeeRequest
        { EmpCode = $"Q-{suffix}", FullName = "Quarantine Worker", ShiftId = shift.Id }, default);
        Assert.True(employee.IsSuccess, employee.Error);
        var device = new AppDevice { Id = Guid.NewGuid(), Name = $"Q Device {suffix}", Brand = "hikvision", IpAddress = "10.40.50.60", Port = Random.Shared.Next(20000, 60000), Protocol = "http" };
        db.Devices.Add(device); await db.SaveChangesAsync();
        var eventKey = $"q-evt-{suffix}";
        var quarantined = new AppUnmatchedDeviceEvent
        {
            Id = Guid.NewGuid(), DeviceId = device.Id, EventKey = eventKey, EmployeeCode = $"UNKNOWN-{suffix}",
            PunchTime = DateTimeOffset.UtcNow, VerificationType = "card", Direction = "in", ReceivedAt = DateTimeOffset.UtcNow
        };
        db.UnmatchedDeviceEvents.Add(quarantined); await db.SaveChangesAsync();

        var first = await attendance.MapQuarantinedAsync(quarantined.Id, employee.Value!.Id, default);
        Assert.True(first.IsSuccess, first.Error);
        Assert.False(first.Value!.AlreadyMapped);
        var second = await attendance.MapQuarantinedAsync(quarantined.Id, employee.Value.Id, default);
        Assert.True(second.IsSuccess);
        Assert.True(second.Value!.AlreadyMapped);
        Assert.Equal(1, await db.AttendanceLogs.CountAsync(x => x.EventKey == eventKey && x.EmployeeId == employee.Value.Id));
        var failed = await attendance.MapQuarantinedAsync(quarantined.Id, Guid.NewGuid(), default);
        Assert.False(failed.IsSuccess);
    }

    [Fact(Timeout = 60000)]
    public async Task AccessLevelAssignment_PersistsOnEmployee()
    {
        if (!fixture.Enabled) return;
        await using var db = fixture.NewContext();
        var (employees, _, _, _, _) = Build(db);
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var levels = new AccessLevelService(db, new NullAudit(), NullLogger<AccessLevelService>.Instance);
        var level = await levels.CreateAsync(new AttendanceSystem.Application.DTOs.AccessLevels.SaveAccessLevelRequest($"Level {suffix}"), default);
        Assert.True(level.IsSuccess, level.Error);
        var employee = await employees.CreateAsync(new AttendanceSystem.Application.DTOs.Employees.CreateEmployeeRequest { EmpCode = $"L-{suffix}", FullName = "Level Worker" }, default);
        Assert.True(employee.IsSuccess);
        var applied = await levels.ApplyAsync(level.Value!.Id, new AttendanceSystem.Application.DTOs.AccessLevels.ApplyAccessLevelRequest([employee.Value!.Id]), default);
        Assert.True(applied.IsSuccess, applied.Error);
        Assert.Equal(1, applied.Value);
        Assert.Equal(level.Value.Id, (await employees.GetAsync(employee.Value.Id, default))!.AccessLevelId);
    }

    [Fact(Timeout = 60000)]
    public async Task ConcurrentAuthenticatedReads_CompleteWithinTimeout()
    {
        if (!fixture.Enabled) return;
        await using var db = fixture.NewContext();
        var (employees, devices, attendance, _, _) = Build(db);
        var completed = 0;
        var tasks = Enumerable.Range(0, 10).Select(async _ =>
        {
            await using var context = fixture.NewContext();
            var (employeeService, deviceService, attendanceService, _, _) = Build(context);
            await employeeService.ListAsync(1, 5, null, null, null, null, default);
            await deviceService.ListAsync(1, 5, null, null, null, default);
            await attendanceService.GetDailyAsync(new DateOnly(2026, 2, 3), null, null, null, 1, 5, default);
            Interlocked.Increment(ref completed);
        });
        await Task.WhenAll(tasks);


    }

    internal sealed class NullAudit : AttendanceSystem.Application.Abstractions.IAuditService
    { public Task LogAsync(string action, string entityType, Guid? entityId, object? details, CancellationToken cancellationToken) => Task.CompletedTask; }

    internal sealed class StubSettings : ISystemSettingsService
    {
        public Task<SystemSettingsDto> GetAsync(CancellationToken cancellationToken = default) => Task.FromResult(new SystemSettingsDto("T", "Asia/Karachi", null, null, "15 0 * * *", 3, 15, "0 23 * * *", "backups", 30, 30, 24));
        public Task<string> GetTimeZoneIdAsync(CancellationToken cancellationToken = default) => Task.FromResult("Asia/Karachi");
        public Task<Guid?> GetDefaultPunchPolicyIdAsync(CancellationToken cancellationToken = default) => Task.FromResult<Guid?>(null);
        public Task<Guid?> GetDefaultShiftIdAsync(CancellationToken cancellationToken = default) => Task.FromResult<Guid?>(null);
        public Task<int> GetLicenseWarningDaysAsync(CancellationToken cancellationToken = default) => Task.FromResult(15);
        public Task<SystemSettingsDto> SaveAsync(SaveSystemSettingsRequest request, CancellationToken cancellationToken = default) => GetAsync(cancellationToken);
        public Task EnsureDefaultsAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
    internal sealed class FixedZone : IInstallationTimeZone { public Task<TimeZoneInfo> GetAsync(CancellationToken cancellationToken = default) => Task.FromResult(TimeZoneInfo.FindSystemTimeZoneById("Asia/Karachi")); }
    private sealed class AllowAllLicense : ILicenseEnforcement
    {
        public Task<LicenseEnforcement> GetAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new LicenseEnforcement(LicenseMode.Active, true, true, true, true, true, true, 90, null));
    }
    private sealed class AllowLocalNetwork : AttendanceSystem.Application.Abstractions.IDeviceNetworkPolicy
    {
        public AttendanceSystem.Application.Abstractions.DeviceNetworkDecision Validate(string host) => new(true, string.Empty);
    }
    private sealed class NullConnectionManager : IDeviceConnectionManager
    {
        public Task<(ConnectedDevice?, string)> GetOrConnectAsync(Guid deviceId, string brand, DeviceConnection connection, CancellationToken cancellationToken) => Task.FromResult<(ConnectedDevice?, string)>((null, "not connected"));
        public void Invalidate(Guid deviceId) { }
    }

    private sealed class NullRealtimeNotifier : AttendanceSystem.Infrastructure.Realtime.IDeviceRealtimeNotifier
    {
        public Task NotifyConnectionStateChangedAsync(Guid deviceId, string deviceName, string brand, string state, Guid? eventId = null) => Task.CompletedTask;
        public Task NotifyHealthUpdatedAsync(Guid deviceId, string state, DateTimeOffset? lastSeenAt, DateTimeOffset? lastSynchronizedAt, int consecutiveFailures, DateTimeOffset? nextRetryAt, string? lastError, int recordsRetrieved, int recordsAccepted, Guid? eventId = null) => Task.CompletedTask;
        public Task NotifyDiscoveryStartedAsync(Guid scanId, string initiatedBy) => Task.CompletedTask;
        public Task NotifyDiscoveryProgressAsync(Guid scanId, int progress, int devicesFound, string currentStage) => Task.CompletedTask;
        public Task NotifyDeviceDiscoveredAsync(Guid scanId, string ipAddress, int? port, string? protocol, string? manufacturer, string? model, string? serialNumber, string status) => Task.CompletedTask;
        public Task NotifyDiscoveryCompletedAsync(Guid scanId, int totalDevices, bool success) => Task.CompletedTask;
        public Task NotifySynchronizationStartedAsync(Guid deviceId, string deviceName) => Task.CompletedTask;
        public Task NotifySynchronizationProgressAsync(Guid deviceId, int recordsProcessed, int recordsAccepted, int duplicatesIgnored, int quarantined, string currentStage) => Task.CompletedTask;
        public Task NotifySynchronizationCompletedAsync(Guid deviceId, string deviceName, bool succeeded, int recordsAccepted, int duplicatesIgnored, int quarantined, int failed, string? errorMessage) => Task.CompletedTask;
        public Task NotifySynchronizationFailedAsync(Guid deviceId, string deviceName, string errorMessage) => Task.CompletedTask;
        public Task NotifyAttendanceRecordAcceptedAsync(Guid deviceId, string employeeCode, DateTimeOffset punchTime, string direction, Guid? attendanceLogId) => Task.CompletedTask;
        public Task NotifyNotificationCreatedAsync(Guid notificationId, Guid deviceId, string deviceName, string severity, string title, string message) => Task.CompletedTask;
    }

    private sealed class NullPhotoStorage : AttendanceSystem.Application.Abstractions.IEmployeePhotoStorage
    {
        public Task<string> StoreAsync(Guid employeeId, Stream stream, string contentType, CancellationToken cancellationToken) => Task.FromResult(string.Empty);
        public Task<Stream?> GetAsync(Guid employeeId, string storageKey, CancellationToken cancellationToken) => Task.FromResult<Stream?>(null);
        public Task<bool> DeleteAsync(Guid employeeId, string storageKey, CancellationToken cancellationToken) => Task.FromResult(false);
        public string GetPublicUrl(Guid employeeId, string storageKey) => string.Empty;
        public Task<bool> ExistsAsync(Guid employeeId, string storageKey, CancellationToken cancellationToken) => Task.FromResult(false);
    }
}
