using AttendanceSystem.Application.Access;
using AttendanceSystem.Application.DTOs.Devices;
using AttendanceSystem.Application.Licensing;
using AttendanceSystem.Application.Settings;
using AttendanceSystem.Application.Time;
using AttendanceSystem.DAL;
using AttendanceSystem.Infrastructure.Licensing;
using AttendanceSystem.Infrastructure.Persistence;
using AttendanceSystem.Infrastructure.Services;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace AttendanceSystem.UnitTests.Hardware;

public sealed class AccessDecisionTests
{
    private static readonly Guid EmployeeId = Guid.NewGuid();
    private static readonly Guid DoorId = Guid.NewGuid();
    private static readonly Guid LevelId = Guid.NewGuid();
    private static readonly Guid ZoneId = Guid.NewGuid();
    private static readonly Guid CalendarId = Guid.NewGuid();
    private static readonly DateTimeOffset At = new(2026, 1, 15, 9, 0, 0, TimeSpan.Zero); // Thursday 09:00 UTC

    [Fact]
    public async Task AccessLevelWithNoTimeZone_GrantsLinkedDoor()
    {
        await using var db = await SeedAsync();
        var result = await Service(db).EvaluateDoorAccessAsync(EmployeeId, DoorId, At, default);
        result.Allowed.Should().BeTrue();
        result.Source.Should().Be(AccessDecisionSource.AccessLevel);
    }

    [Fact]
    public async Task DoorNotInAccessLevel_IsDenied()
    {
        await using var db = await SeedAsync();
        var result = await Service(db).EvaluateDoorAccessAsync(EmployeeId, Guid.NewGuid(), At, default);
        result.Allowed.Should().BeFalse();
        result.Source.Should().Be(AccessDecisionSource.AccessLevel);
    }

    [Fact]
    public async Task InsideWeeklySchedule_IsAllowed()
    {
        await using var db = await SeedAsync(withZone: true);
        var result = await Service(db).EvaluateDoorAccessAsync(EmployeeId, DoorId, At, default);
        result.Allowed.Should().BeTrue();
    }

    [Fact]
    public async Task OutsideWeeklySchedule_IsDenied()
    {
        await using var db = await SeedAsync(withZone: true);
        var result = await Service(db).EvaluateDoorAccessAsync(EmployeeId, DoorId, At.AddHours(10), default);
        result.Allowed.Should().BeFalse();
        result.Source.Should().Be(AccessDecisionSource.OutsideSchedule);
    }

    [Fact]
    public async Task Holiday_DeniesAccess()
    {
        await using var db = await SeedAsync(withZone: true);
        db.Holidays.Add(new AppHoliday { Id = Guid.NewGuid(), CalendarId = CalendarId, Date = DateOnly.FromDateTime(At.UtcDateTime), Name = "Holiday" });
        await db.SaveChangesAsync();
        var result = await Service(db).EvaluateDoorAccessAsync(EmployeeId, DoorId, At, default);
        result.Allowed.Should().BeFalse();
        result.Source.Should().Be(AccessDecisionSource.Holiday);
    }

    [Fact]
    public async Task ActiveOverride_WinsOverDeny()
    {
        await using var db = await SeedAsync();
        db.EmployeeDoorOverrides.Add(new AppEmployeeDoorOverride
        {
            Id = Guid.NewGuid(), EmployeeId = EmployeeId, DoorId = DoorId, Allowed = true,
            ValidFrom = At.AddHours(-1), ValidTo = At.AddHours(1), Reason = "Maintenance"
        });
        await db.SaveChangesAsync();
        var result = await Service(db).EvaluateDoorAccessAsync(EmployeeId, DoorId, At, default);
        result.Allowed.Should().BeTrue();
        result.Source.Should().Be(AccessDecisionSource.Override);
    }

    [Fact]
    public async Task ExpiredOverride_IsIgnored()
    {
        await using var db = await SeedAsync();
        db.EmployeeDoorOverrides.Add(new AppEmployeeDoorOverride
        {
            Id = Guid.NewGuid(), EmployeeId = EmployeeId, DoorId = DoorId, Allowed = true,
            ValidFrom = At.AddDays(-2), ValidTo = At.AddDays(-1), Reason = "Old"
        });
        await db.SaveChangesAsync();
        var result = await Service(db).EvaluateDoorAccessAsync(EmployeeId, DoorId, At, default);
        result.Allowed.Should().BeTrue(); // falls back to the access level
        result.Source.Should().Be(AccessDecisionSource.AccessLevel);
    }

    [Fact]
    public async Task InactiveEmployee_IsDenied()
    {
        await using var db = await SeedAsync();
        var employee = await db.Employees.SingleAsync(x => x.Id == EmployeeId);
        employee.Status = "inactive";
        await db.SaveChangesAsync();
        var result = await Service(db).EvaluateDoorAccessAsync(EmployeeId, DoorId, At, default);
        result.Allowed.Should().BeFalse();
    }

    private static AccessDecisionService Service(AppDbContext db)
        => new(db, new FixedZone(TimeZoneInfo.Utc));

    private static async Task<AppDbContext> SeedAsync(bool withZone = false)
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.Doors.Add(new AppDoor { Id = DoorId, Name = "Main", Status = "locked" });
        db.AccessLevels.Add(new AppAccessLevel { Id = LevelId, Name = "Staff", TimeZoneId = withZone ? ZoneId : null });
        db.AccessLevelDoors.Add(new AppAccessLevelDoor { AccessLevelId = LevelId, DoorId = DoorId });
        db.Employees.Add(new AppEmployee { Id = EmployeeId, EmpCode = "E-1", FullName = "T", Status = "active", AccessLevelId = LevelId });
        if (withZone)
        {
            db.HolidayCalendars.Add(new AppHolidayCalendar { Id = CalendarId, Name = "PK" });
            db.TimeZones.Add(new AppTimeZone { Id = ZoneId, Name = "Office", Is24_7 = false, HolidayCalendarId = CalendarId });
            db.TimeZoneSchedules.Add(new AppTimeZoneSchedule
            {
                Id = Guid.NewGuid(), TimeZoneId = ZoneId, DayOfWeek = (short)At.UtcDateTime.DayOfWeek,
                StartTime = new TimeOnly(8, 0), EndTime = new TimeOnly(17, 0)
            });
        }
        await db.SaveChangesAsync();
        return db;
    }

    private sealed class FixedZone(TimeZoneInfo zone) : IInstallationTimeZone
    {
        public Task<TimeZoneInfo> GetAsync(CancellationToken cancellationToken = default) => Task.FromResult(zone);
    }
}

public sealed class DoorEventIngestionTests
{
    private static readonly Guid DeviceId = Guid.NewGuid();
    private static readonly Guid DoorId = Guid.NewGuid();
    private static readonly Guid EmployeeId = Guid.NewGuid();

    [Fact]
    public async Task Events_AreStoredWithAlarmsAndDeduplicated()
    {
        await using var db = await SeedAsync();
        var service = new DoorEventIngestionService(db, NullLogger<DoorEventIngestionService>.Instance);
        var events = new[]
        {
            new DeviceAccessEvent("E-1", DateTimeOffset.UtcNow.AddMinutes(-5), "granted", null, 0, "v-1", "{}"),
            new DeviceAccessEvent("E-1", DateTimeOffset.UtcNow.AddMinutes(-4), "denied", "invalid card", 0, "v-2", "{}"),
            new DeviceAccessEvent("E-1", DateTimeOffset.UtcNow.AddMinutes(-3), "forced", "door forced", 0, "v-3", "{}")
        };

        var first = await service.StoreAsync(DeviceId, events, default);
        first.Stored.Should().Be(3);
        first.Alarms.Should().Be(1);

        var second = await service.StoreAsync(DeviceId, events, default);
        second.Stored.Should().Be(0);
        second.Duplicates.Should().Be(3);
        (await db.DoorEvents.CountAsync()).Should().Be(3);
        (await db.OutboxEvents.CountAsync(x => x.EventType == "DoorEventReceived")).Should().Be(3);
        (await db.OutboxEvents.CountAsync(x => x.EventType == "AlarmRaised")).Should().Be(1);
    }

    [Fact]
    public void DeterministicIdentity_MatchesForSameEventWithoutVendorId()
    {
        var time = DateTimeOffset.UtcNow;
        var first = new DeviceAccessEvent("E-1", time, "granted", null, 0, null, null);
        var second = new DeviceAccessEvent("e-1", time, "granted", null, 0, null, null);
        DoorEventIngestionService.ComputeKey(DeviceId, first).Should().Be(DoorEventIngestionService.ComputeKey(DeviceId, second));
    }

    private static async Task<AppDbContext> SeedAsync()
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.Devices.Add(new AppDevice { Id = DeviceId, Name = "D", Brand = "hikvision", IpAddress = "10.0.0.5", Port = 80, Protocol = "http" });
        db.Doors.Add(new AppDoor { Id = DoorId, Name = "Main", Status = "locked" });
        db.Set<AppDoorDevice>().Add(new AppDoorDevice { DoorId = DoorId, DeviceId = DeviceId, Direction = "entry" });
        db.Employees.Add(new AppEmployee { Id = EmployeeId, EmpCode = "E-1", FullName = "T", Status = "active" });
        await db.SaveChangesAsync();
        return db;
    }
}

public sealed class LicenseEnforcementTests
{
    [Theory]
    [InlineData("Active", LicenseMode.Active, true, true, true)]
    [InlineData("Grace", LicenseMode.Grace, true, true, true)]
    [InlineData("Expired", LicenseMode.ExpiredReadOnly, true, false, false)]
    [InlineData("ClockRollback", LicenseMode.ClockRollback, true, false, false)]
    [InlineData("NoLicense", LicenseMode.NoLicense, true, false, false)]
    public async Task Policy_AllowsPassiveIngestionButRestrictsManagementWhenExpired(
        string status, LicenseMode expectedMode, bool ingestion, bool management, bool doorControl)
    {
        var enforcement = new LicenseEnforcementService(new FakeLicense(status), new FakeSettings());
        var policy = await enforcement.GetAsync();
        policy.Mode.Should().Be(expectedMode);
        policy.AllowPassiveIngestion.Should().Be(ingestion);
        policy.AllowManagementWrites.Should().Be(management);
        policy.AllowDoorControl.Should().Be(doorControl);
        policy.AllowBackup.Should().BeTrue();
        policy.AllowReporting.Should().BeTrue();
        policy.AllowRenewal.Should().BeTrue();
    }

    private sealed class FakeLicense(string status) : ILicenseService
    {
        public Task<LicenseStatus> GetStatusAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(new LicenseStatus(status, 3, status is "Expired" or "ClockRollback" or "NoLicense", "test"));
    }

    private sealed class FakeSettings : ISystemSettingsService
    {
        public Task<SystemSettingsDto> GetAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(new SystemSettingsDto("T", "UTC", null, null, "15 0 * * *", 3, 15, "0 23 * * *", "b", 30, 30, 24));
        public Task<string> GetTimeZoneIdAsync(CancellationToken cancellationToken = default) => Task.FromResult("UTC");
        public Task<Guid?> GetDefaultPunchPolicyIdAsync(CancellationToken cancellationToken = default) => Task.FromResult<Guid?>(null);
        public Task<Guid?> GetDefaultShiftIdAsync(CancellationToken cancellationToken = default) => Task.FromResult<Guid?>(null);
        public Task<int> GetLicenseWarningDaysAsync(CancellationToken cancellationToken = default) => Task.FromResult(15);
        public Task<SystemSettingsDto> SaveAsync(SaveSystemSettingsRequest request, CancellationToken cancellationToken = default) => GetAsync(cancellationToken);
        public Task EnsureDefaultsAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}
