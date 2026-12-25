using AttendanceSystem.DAL;
using AttendanceSystem.DAL.Drivers;
using AttendanceSystem.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AttendanceSystem.Infrastructure.Services;

public static class EventSnapshotQueue
{
    public static async Task EnqueueAsync(AppDbContext db, AppDevice device, DeviceConnection connection,
        IReadOnlyList<DevicePunch> punches, CancellationToken ct)
    {
        var policy = await db.ImagePrivacySettings.AsNoTracking().SingleOrDefaultAsync(x => x.Id == 1, ct);
        if (policy?.SnapshotCollectionEnabled != true) return;
        var now = DateTimeOffset.UtcNow;
        var cutoff = now.AddDays(-policy.SnapshotRetentionDays);
        var eligible = punches.Where(x => x.PunchTime >= cutoff && !string.IsNullOrWhiteSpace(x.VendorEventId) &&
            HikvisionEventPicture.TryResolve(connection, x.EventPictureUrl, out _))
            .GroupBy(x => PunchIdentity.Compute(device.Id, x.EmployeeCode, x.PunchTime, x.Direction, x.VendorEventId))
            .ToDictionary(x => x.Key, x => x.First());
        if (eligible.Count == 0) return;
        var keys = eligible.Keys.ToArray();
        var logs = await db.AttendanceLogs.AsNoTracking().Include(x => x.Employee).Where(x => x.DeviceId == device.Id && x.EventKey != null && keys.Contains(x.EventKey) &&
            !db.AttendanceSnapshots.Any(s => s.AttendanceLogId == x.Id)).ToListAsync(ct);
        foreach (var log in logs)
        {
            var punch = eligible[log.EventKey!];
            if (log.PunchTime != punch.PunchTime || log.Employee is null || !string.Equals(log.Employee.EmpCode, punch.EmployeeCode.Trim(), StringComparison.OrdinalIgnoreCase) || !HikvisionEventPicture.TryResolve(connection, punch.EventPictureUrl, out var uri)) continue;
            db.AttendanceSnapshots.Add(new AppAttendanceSnapshot { Id = Guid.NewGuid(), AttendanceLogId = log.Id,
                EmployeeId = log.EmployeeId, DeviceId = device.Id, CapturedAt = log.PunchTime.ToUniversalTime(),
                CreatedAt = now, SourceUrl = uri.AbsoluteUri, NextAttemptAt = now });
        }
        await db.SaveChangesAsync(ct);
    }
}
