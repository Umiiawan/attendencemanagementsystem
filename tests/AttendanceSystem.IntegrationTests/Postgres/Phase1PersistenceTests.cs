using AttendanceSystem.Application.Abstractions;
using AttendanceSystem.Application.DTOs.Attendance;
using AttendanceSystem.Application.DTOs.MasterData;
using AttendanceSystem.Application.Settings;
using AttendanceSystem.Application.Time;
using AttendanceSystem.Infrastructure.Persistence;
using AttendanceSystem.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace AttendanceSystem.IntegrationTests.Postgres;

/// <summary>
/// Real PostgreSQL checks for guarantees that the in-memory provider cannot express (unique indexes,
/// concurrent ingestion). Requires an isolated database supplied through ATTENDANCE_TEST_DB; the suite
/// reports itself as not applicable when the variable is absent instead of touching any other database.
/// </summary>
public sealed class Phase1PersistenceTests : IAsyncLifetime
{
    private readonly string? _connectionString = Environment.GetEnvironmentVariable("ATTENDANCE_TEST_DB");
    private AppDbContext _db = null!;

    public bool Available => !string.IsNullOrWhiteSpace(_connectionString);

    public async Task InitializeAsync()
    {
        if (!Available) return;
        _db = CreateContext();
        await _db.Database.MigrateAsync();
    }

    public async Task DisposeAsync()
    {
        if (Available) await _db.DisposeAsync();
    }

    [Fact]
    public async Task ConcurrentIngestion_StoresEachDeviceEventExactlyOnce()
    {
        if (!Available) return;
        var device = await SeedDeviceAsync();
        var code = $"CONC-{Guid.NewGuid():N}"[..16];
        var employee = await SeedEmployeeAsync(code);

        var zone = TimeZoneInfo.FindSystemTimeZoneById("Asia/Karachi");
        var localDate = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, zone).DateTime);
        var punches = new[]
        {
            new PunchRecord(code, AttendanceSystem.Infrastructure.Time.TimeZoneResolver.LocalToUtc(zone, localDate, new TimeOnly(9, 0)), "fingerprint", "in"),
            new PunchRecord(code, AttendanceSystem.Infrastructure.Time.TimeZoneResolver.LocalToUtc(zone, localDate, new TimeOnly(17, 0)), "fingerprint", "out")
        };

        var processors = Enumerable.Range(0, 4).Select(_ => CreateProcessor()).ToArray();
        await Task.WhenAll(processors.Select(p => p.StoreAndProcessAsync(device.Id, punches, CancellationToken.None)));

        var logs = await _db.AttendanceLogs.CountAsync(x => x.EmployeeId == employee.Id);
        Assert.Equal(2, logs);
        var duplicates = await _db.AttendanceLogs.Where(x => x.EmployeeId == employee.Id && x.EventKey != null)
            .GroupBy(x => new { x.DeviceId, x.EventKey }).CountAsync(g => g.Count() > 1);
        Assert.Equal(0, duplicates);

        var summary = await _db.AttendanceSummaries.SingleAsync(x => x.EmployeeId == employee.Id);
        Assert.Equal(480, summary.TotalWorkMinutes);
    }

    [Fact]
    public async Task LastActiveAdministrator_CannotBeDeactivatedOrDemoted()
    {
        if (!Available) return;
        var suffix = Guid.NewGuid().ToString("N")[..6];
        await _db.Users.ExecuteDeleteAsync();
        var users = new UserService(_db, new BcryptPasswordHasher(), new NullAudit(), NullLogger<UserService>.Instance);
        var admin = await users.CreateAsync(new CreateUserRequest
        {
            Username = $"admin-{suffix}", FullName = "Only Admin", Role = "admin", Password = "CorrectHorse9!"
        }, default);
        Assert.True(admin.IsSuccess);

        var demote = await users.UpdateAsync(admin.Value!.Id, new UpdateUserRequest { FullName = "Only Admin", Role = "user", IsActive = true }, default);
        Assert.False(demote.IsSuccess);
        Assert.Equal("LAST_ADMIN", demote.ErrorCode);

        var second = await users.CreateAsync(new CreateUserRequest
        {
            Username = $"admin2-{suffix}", FullName = "Second Admin", Role = "admin", Password = "CorrectHorse9!"
        }, default);
        Assert.True(second.IsSuccess);
        var nowAllowed = await users.UpdateAsync(admin.Value.Id, new UpdateUserRequest { FullName = "Only Admin", Role = "user", IsActive = true }, default);
        Assert.True(nowAllowed.IsSuccess);
    }

    [Fact]
    public async Task MasterData_RejectsDuplicateNamesAndInvalidReferences()
    {
        if (!Available) return;
        var suffix = Guid.NewGuid().ToString("N")[..6];
        var departments = new DepartmentService(_db, new NullAudit(), NullLogger<DepartmentService>.Instance);
        var first = await departments.CreateAsync(new SaveDepartmentRequest { Name = $"Dept-{suffix}" }, default);
        Assert.True(first.IsSuccess);
        var duplicate = await departments.CreateAsync(new SaveDepartmentRequest { Name = $"dept-{suffix}" }, default);
        Assert.False(duplicate.IsSuccess);
        Assert.Equal("DUPLICATE", duplicate.ErrorCode);
        var badPolicy = await departments.CreateAsync(new SaveDepartmentRequest { Name = $"Dept2-{suffix}", DefaultPunchPolicyId = Guid.NewGuid() }, default);
        Assert.Equal("NOT_FOUND_POLICY", badPolicy.ErrorCode);

        var shifts = new ShiftService(_db, new NullAudit(), NullLogger<ShiftService>.Instance);
        var badDays = await shifts.CreateAsync(new SaveShiftRequest
        {
            Name = $"Shift-{suffix}", StartTime = new TimeOnly(9, 0), EndTime = new TimeOnly(17, 0), WorkingDays = "1,9"
        }, default);
        Assert.Equal("INVALID_WORKING_DAYS", badDays.ErrorCode);
        var zeroLength = await shifts.CreateAsync(new SaveShiftRequest
        {
            Name = $"Shift2-{suffix}", StartTime = new TimeOnly(9, 0), EndTime = new TimeOnly(9, 0)
        }, default);
        Assert.Equal("INVALID_TIMES", zeroLength.ErrorCode);
    }

    [Fact]
    public async Task Settings_RejectUnknownTimeZoneAndPersistValidValues()
    {
        if (!Available) return;
        var settings = new SystemSettingsService(_db, new NullAudit(), NullLogger<SystemSettingsService>.Instance);
        await Assert.ThrowsAsync<ArgumentException>(() => settings.SaveAsync(new SaveSystemSettingsRequest
        {
            CompanyName = "Test Co", TimeZone = "Mars/Olympus", DailyFinalizationCron = "15 0 * * *",
            BackupCron = "0 23 * * *", BackupDirectory = "backups"
        }, default));

        var saved = await settings.SaveAsync(new SaveSystemSettingsRequest
        {
            CompanyName = "Test Co", TimeZone = "Asia/Karachi", DailyFinalizationCron = "15 0 * * *",
            BackupCron = "0 23 * * *", BackupDirectory = "backups", LicenseWarningDays = 21
        }, default);
        Assert.Equal("Asia/Karachi", saved.TimeZone);
        Assert.Equal(21, await settings.GetLicenseWarningDaysAsync(default));
    }

    private PunchProcessor CreateProcessor()
    {
        var context = CreateContext();
        return new PunchProcessor(context, new FixedTimeZone(), new StubSettings());
    }

    private AppDbContext CreateContext()
        => new(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(_connectionString).Options);

    private async Task<AppDevice> SeedDeviceAsync()
    {
        var port = Random.Shared.Next(20000, 60000);
        var device = new AppDevice
        {
            Id = Guid.NewGuid(), Name = $"Test {port}", Brand = "hikvision", IpAddress = "127.0.0.1", Port = port,
            Protocol = "http", Status = "offline"
        };
        _db.Devices.Add(device);
        await _db.SaveChangesAsync();
        return device;
    }

    private async Task<AppEmployee> SeedEmployeeAsync(string code)
    {
        var shift = new AppShift
        {
            Id = Guid.NewGuid(), Name = $"S-{code}", StartTime = new TimeOnly(9, 0),
            EndTime = new TimeOnly(17, 0), WorkingDays = null, IsActive = true
        };
        var policy = await _db.PunchPolicies.FirstOrDefaultAsync();
        if (policy is null)
        {
            policy = new AppPunchPolicy { Id = Guid.NewGuid(), Name = "Test", Type = "two_punch", IsDefault = true };
            _db.PunchPolicies.Add(policy);
        }
        var employee = new AppEmployee
        {
            Id = Guid.NewGuid(), EmpCode = code, FullName = "Concurrency Test", Status = "active", ShiftId = shift.Id
        };
        _db.Shifts.Add(shift);
        _db.Employees.Add(employee);
        await _db.SaveChangesAsync();
        return employee;
    }

    private sealed class FixedTimeZone : IInstallationTimeZone
    {
        public Task<TimeZoneInfo> GetAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(TimeZoneInfo.FindSystemTimeZoneById("Asia/Karachi"));
    }

    private sealed class StubSettings : ISystemSettingsService
    {
        public Task<SystemSettingsDto> GetAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(new SystemSettingsDto("Test", "Asia/Karachi", null, null, "15 0 * * *", 3, 15, "0 23 * * *", "backups", 30, 30, 24));
        public Task<string> GetTimeZoneIdAsync(CancellationToken cancellationToken = default) => Task.FromResult("Asia/Karachi");
        public Task<Guid?> GetDefaultPunchPolicyIdAsync(CancellationToken cancellationToken = default) => Task.FromResult<Guid?>(null);
        public Task<Guid?> GetDefaultShiftIdAsync(CancellationToken cancellationToken = default) => Task.FromResult<Guid?>(null);
        public Task<int> GetLicenseWarningDaysAsync(CancellationToken cancellationToken = default) => Task.FromResult(15);
        public Task<SystemSettingsDto> SaveAsync(SaveSystemSettingsRequest request, CancellationToken cancellationToken = default) => GetAsync(cancellationToken);
        public Task EnsureDefaultsAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class NullAudit : IAuditService
    {
        public Task LogAsync(string action, string entityType, Guid? entityId, object? details, CancellationToken cancellationToken)
            => Task.CompletedTask;
    }
}
