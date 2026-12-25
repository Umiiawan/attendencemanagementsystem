using AttendanceSystem.DAL;
using AttendanceSystem.Infrastructure.Persistence;
using AttendanceSystem.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AttendanceSystem.UnitTests.Hardware;

public sealed class H10SnapshotQueueTests
{
    [Theory]
    [InlineData(false, "/photo.jpg", "E1", 0)]
    [InlineData(true, "https://example.com/photo.jpg", "E1", 0)]
    [InlineData(true, "/photo.jpg", "E2", 0)]
    [InlineData(true, "/photo.jpg", "E1", 1)]
    public async Task QueueOnlyOptedInMatchingAttendanceAndDeduplicate(bool enabled, string url, string code, int expected)
    {
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var employee = new AppEmployee { Id = Guid.NewGuid(), EmpCode = "E1", FullName = "Fixture" };
        var device = new AppDevice { Id = Guid.NewGuid(), Brand = "hikvision" };
        var now = DateTimeOffset.UtcNow;
        var log = new AppAttendanceLog { Id = Guid.NewGuid(), DeviceId = device.Id, EmployeeId = employee.Id,
            PunchTime = now, EventKey = PunchIdentity.Compute(device.Id, "E1", now, "in", "v1") };
        db.Employees.Add(employee); db.Devices.Add(device); db.AttendanceLogs.Add(log);
        db.ImagePrivacySettings.Add(new AppImagePrivacySetting { Id = 1, SnapshotCollectionEnabled = enabled });
        await db.SaveChangesAsync();
        var conn = new DeviceConnection("192.168.1.25", 443, "https", null, null);
        DevicePunch[] punches = [new(code, now, "face", "in", VendorEventId: "v1") { EventPictureUrl = url }];
        await EventSnapshotQueue.EnqueueAsync(db, device, conn, punches, default);
        await EventSnapshotQueue.EnqueueAsync(db, device, conn, punches, default);
        var rows = await db.AttendanceSnapshots.ToListAsync();
        Assert.Equal(expected, rows.Count);
        if (expected == 1) { Assert.Equal(log.Id, rows[0].AttendanceLogId); Assert.Empty(rows[0].StorageKey); Assert.NotNull(rows[0].SourceUrl); }
        Assert.Equal(1, await db.AttendanceLogs.CountAsync());
        Assert.Equal(0, await db.DoorEvents.CountAsync());
    }
}
