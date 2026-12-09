using AttendanceSystem.Application.Abstractions;
using AttendanceSystem.Application.DTOs.Devices;
using AttendanceSystem.DAL;
using AttendanceSystem.Infrastructure.Persistence;
using AttendanceSystem.Infrastructure.Security;
using AttendanceSystem.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace AttendanceSystem.IntegrationTests.Postgres;

/// <summary>
/// PostgreSQL-only guarantees for Phase 2: encrypted credentials at rest, door-event uniqueness under
/// concurrency, employee/device sync uniqueness and cursor persistence.
/// </summary>
public sealed class Phase2PersistenceTests : IAsyncLifetime
{
    private readonly string? _connectionString = Environment.GetEnvironmentVariable("ATTENDANCE_TEST_DB");
    private readonly string _keyDirectory = Path.Combine(Path.GetTempPath(), $"dsh-phase2-key-{Guid.NewGuid():N}");
    private AppDbContext _db = null!;

    public bool Available => !string.IsNullOrWhiteSpace(_connectionString);

    public async Task InitializeAsync()
    {
        if (!Available) return;
        Directory.CreateDirectory(_keyDirectory);
        _db = CreateContext();
        await _db.Database.MigrateAsync();
    }

    public Task DisposeAsync()
    {
        try { if (Directory.Exists(_keyDirectory)) Directory.Delete(_keyDirectory, true); } catch (IOException) { }
        return Task.CompletedTask;
    }

    [Fact]
    public async Task DeviceCredentials_AreEncryptedAtRestAndNeverStoredAsPlaintext()
    {
        if (!Available) return;
        var protector = new DeviceCredentialProtector(Path.Combine(_keyDirectory, "key.dat"));
        var device = new AppDevice
        {
            Id = Guid.NewGuid(), Name = $"Cred {Guid.NewGuid():N}"[..20], Brand = "hikvision", IpAddress = "10.10.10.10",
            Port = Random.Shared.Next(20000, 60000), Protocol = "http", IsEnabled = true,
            CredentialsEncrypted = protector.Protect(DeviceCredentialResolver.Serialize(new DeviceCredentialValues("admin", "SuperSecret1!", "key")))
        };
        _db.Devices.Add(device);
        await _db.SaveChangesAsync();

        var stored = await _db.Database.SqlQueryRaw<string>(
            "SELECT credentials_encrypted AS \"Value\" FROM devices WHERE id = {0}", device.Id).SingleAsync();
        Assert.DoesNotContain("SuperSecret1!", stored);
        Assert.DoesNotContain("admin", stored);
        Assert.Contains("SuperSecret1!", protector.Unprotect(stored));

        var resolved = new DeviceCredentialResolver(protector, NullLogger<DeviceCredentialResolver>.Instance).Resolve(device);
        Assert.Equal("admin", resolved.Username);
        Assert.Equal("SuperSecret1!", resolved.Password);
    }

    [Fact]
    public async Task ConcurrentDoorEvents_AreStoredExactlyOnce()
    {
        if (!Available) return;
        var device = await SeedDeviceAsync();
        var service = new DoorEventIngestionService(_db, NullLogger<DoorEventIngestionService>.Instance);
        var events = new[]
        {
            new DeviceAccessEvent("E-9", DateTimeOffset.UtcNow.AddMinutes(-2), "granted", null, 0, $"v-{Guid.NewGuid():N}", "{}"),
            new DeviceAccessEvent("E-9", DateTimeOffset.UtcNow.AddMinutes(-1), "forced", "forced open", 0, $"v-{Guid.NewGuid():N}", "{}")
        };

        var contexts = Enumerable.Range(0, 4).Select(_ => CreateContext()).ToArray();
        var services = contexts.Select(ctx => new DoorEventIngestionService(ctx, NullLogger<DoorEventIngestionService>.Instance)).ToArray();
        await Task.WhenAll(services.Select(s => s.StoreAsync(device.Id, events, CancellationToken.None)));

        var stored = await _db.DoorEvents.CountAsync(x => x.DeviceId == device.Id);
        Assert.Equal(2, stored);
        var alarms = await _db.OutboxEvents.CountAsync(x => x.EventType == "AlarmRaised");
        Assert.True(alarms >= 1);

        foreach (var context in contexts) await context.DisposeAsync();
    }

    [Fact]
    public async Task SyncCursor_PersistsAcrossContexts()
    {
        if (!Available) return;
        var device = await SeedDeviceAsync();
        var cursor = DateTimeOffset.UtcNow.ToString("O");
        device.SyncCursor = cursor;
        _db.Devices.Update(device);
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        var reloaded = await CreateContext().Devices.AsNoTracking().SingleAsync(x => x.Id == device.Id);
        Assert.Equal(cursor, reloaded.SyncCursor);
    }

    [Fact]
    public async Task EmployeeDeviceSync_IsUniquePerEmployeeAndDevice()
    {
        if (!Available) return;
        var device = await SeedDeviceAsync();
        var employee = new AppEmployee { Id = Guid.NewGuid(), EmpCode = $"SYNC-{Guid.NewGuid():N}"[..20], FullName = "Sync", Status = "active" };
        _db.Employees.Add(employee);
        await _db.SaveChangesAsync();

        _db.EmployeeDeviceSyncs.Add(new AppEmployeeDeviceSync { Id = Guid.NewGuid(), EmployeeId = employee.Id, DeviceId = device.Id, Status = "synced" });
        await _db.SaveChangesAsync();

        _db.EmployeeDeviceSyncs.Add(new AppEmployeeDeviceSync { Id = Guid.NewGuid(), EmployeeId = employee.Id, DeviceId = device.Id, Status = "synced" });
        await Assert.ThrowsAsync<DbUpdateException>(() => _db.SaveChangesAsync());
    }

    private AppDbContext CreateContext()
        => new(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(_connectionString).Options);

    private async Task<AppDevice> SeedDeviceAsync()
    {
        var port = Random.Shared.Next(20000, 65000);
        var device = new AppDevice
        {
            Id = Guid.NewGuid(), Name = $"Dev {port}", Brand = "hikvision", IpAddress = "10.20.30.40",
            Port = port, Protocol = "http", IsEnabled = true
        };
        _db.Devices.Add(device);
        await _db.SaveChangesAsync();
        return device;
    }
}
