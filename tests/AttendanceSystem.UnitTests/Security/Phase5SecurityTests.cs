using AttendanceSystem.Application.DTOs.MasterData;
using AttendanceSystem.Application.Settings;
using AttendanceSystem.Infrastructure.Persistence;
using AttendanceSystem.Infrastructure.Security;
using AttendanceSystem.Infrastructure.Services;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace AttendanceSystem.UnitTests.Security;

public sealed class DeviceNetworkPolicyTests
{
    [Theory]
    [InlineData("127.0.0.1", true)] [InlineData("10.0.0.5", true)] [InlineData("172.16.4.9", true)]
    [InlineData("192.168.1.50", true)] [InlineData("169.254.10.2", true)] [InlineData("::1", true)]
    [InlineData("8.8.8.8", false)] [InlineData("203.0.113.10", false)] [InlineData("0.0.0.0", false)]
    public void LocalDevicesAllowed_PublicBlocked(string host, bool allowed)
        => new DeviceNetworkPolicy([], false).Validate(host).Allowed.Should().Be(allowed);

    [Fact]
    public void Hostname_RequiresExplicitAllowlistAndPin()
    {
        new DeviceNetworkPolicy([], false).Validate("reader.local").Allowed.Should().BeFalse();
        new DeviceNetworkPolicy(["reader.local"], false).Validate("Reader.Local").Allowed.Should().BeFalse();
        var pinned = new DeviceNetworkPolicy(["reader.local"], false, new Dictionary<string,string> { ["reader.local"] = "192.168.10.20" }).Validate("Reader.Local");
        pinned.Allowed.Should().BeTrue();
        pinned.PinnedAddress.Should().Be("192.168.10.20");
    }

    [Fact]
    public void PublicAddresses_CanBeExplicitlyEnabled()
        => new DeviceNetworkPolicy([], true).Validate("203.0.113.10").Allowed.Should().BeTrue();
}

public sealed class SessionInvalidationTests
{
    [Fact]
    public async Task PasswordReset_BumpsTokenVersion()
    {
        await using var db = Db();
        var users = Users(db);
        var created = await users.CreateAsync(new CreateUserRequest { Username = "user1", FullName = "U", Role = "user", Password = "CorrectHorse9!" }, default);
        created.IsSuccess.Should().BeTrue();
        var before = (await db.Users.SingleAsync()).TokenVersion;
        (await users.ResetPasswordAsync(created.Value!.Id, new ResetPasswordRequest { NewPassword = "AnotherHorse9!" }, default)).IsSuccess.Should().BeTrue();
        (await db.Users.SingleAsync()).TokenVersion.Should().BeGreaterThan(before);
    }

    [Fact]
    public async Task Deactivation_BumpsVersion_AndLastAdminProtected()
    {
        await using var db = Db();
        var users = Users(db);
        var admin = await users.CreateAsync(new CreateUserRequest { Username = "admin1", FullName = "A", Role = "admin", Password = "CorrectHorse9!" }, default);
        var standardUser = await users.CreateAsync(new CreateUserRequest { Username = "user1", FullName = "G", Role = "user", Password = "CorrectHorse9!" }, default);
        (await users.UpdateAsync(standardUser.Value!.Id, new UpdateUserRequest { FullName = "G", Role = "user", IsActive = false }, default)).IsSuccess.Should().BeTrue();
        (await db.Users.SingleAsync(x => x.Id == standardUser.Value!.Id)).TokenVersion.Should().BeGreaterThan(0);
        var lastAdmin = await users.UpdateAsync(admin.Value!.Id, new UpdateUserRequest { FullName = "A", Role = "admin", IsActive = false }, default);
        lastAdmin.IsSuccess.Should().BeFalse();
        lastAdmin.ErrorCode.Should().Be("LAST_ADMIN");
    }

    private static AppDbContext Db() => new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private static UserService Users(AppDbContext db) => new(db, new BcryptPasswordHasher(), new NullAudit(), NullLogger<UserService>.Instance);
    private sealed class NullAudit : AttendanceSystem.Application.Abstractions.IAuditService
    {
        public Task LogAsync(string action, string entityType, Guid? entityId, object? details, CancellationToken cancellationToken) => Task.CompletedTask;
    }
}

public sealed class LicensePolicyRegressionTests
{
    [Theory]
    [InlineData("Expired", false)] [InlineData("ClockRollback", false)] [InlineData("NoLicense", false)]
    [InlineData("Active", true)] [InlineData("Grace", true)]
    public async Task RestrictedModes_BlockManagementAndDoorControl(string status, bool allowed)
    {
        var policy = await new AttendanceSystem.Infrastructure.Licensing.LicenseEnforcementService(new FakeLicense(status), new FakeSettings()).GetAsync();
        policy.AllowManagementWrites.Should().Be(allowed);
        policy.AllowDoorControl.Should().Be(allowed);
        policy.AllowPassiveIngestion.Should().BeTrue();
        policy.AllowBackup.Should().BeTrue();
        policy.AllowReporting.Should().BeTrue();
        policy.AllowRenewal.Should().BeTrue();
    }

    private sealed class FakeLicense(string status) : AttendanceSystem.Application.Licensing.ILicenseService
    {
        public Task<AttendanceSystem.Application.Licensing.LicenseStatus> GetStatusAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(new AttendanceSystem.Application.Licensing.LicenseStatus(status, 10, status is not ("Active" or "Grace"), null));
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
