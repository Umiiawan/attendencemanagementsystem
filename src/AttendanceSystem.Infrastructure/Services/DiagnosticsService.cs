using System.Reflection;
using AttendanceSystem.Application.Licensing;
using AttendanceSystem.Application.Settings;
using AttendanceSystem.Infrastructure.Persistence;
using AttendanceSystem.Infrastructure.Time;
using Microsoft.EntityFrameworkCore;

namespace AttendanceSystem.Infrastructure.Services;

public sealed record DiagnosticsDto(
    string ApiStatus, string Version, DateTimeOffset GeneratedAt,
    bool DatabaseReachable, int AppliedMigrations, int PendingMigrations, string? DatabaseError,
    DateTimeOffset? WorkerHeartbeatAt, DateTimeOffset? WorkerLastRunAt, bool WorkerHeartbeatStale, string WorkerStatus,
    int OutboxPending, int OutboxDeadLetter, int OutboxFailed,
    DateTimeOffset? LastBackupAt, string? LastBackupStatus, string? LastBackupPath, long? LastBackupBytes, string? LastBackupError,
    long? DiskFreeBytes, long? DiskTotalBytes, string StoragePath,
    string LicenseStatus, int LicenseDaysRemaining, bool LicenseRestricted,
    string TimeZone, string? CompanyName, int EnabledDevices, int DevicesOnline, DateTimeOffset? LastDeviceSyncAt);

/// <summary>
/// Read-only operational diagnostics. Every value comes from the database or the live process; anything that
/// cannot be measured is reported as unavailable rather than healthy. Worker data is only trustworthy while the
/// persisted heartbeat is fresh, so staleness is explicit.
/// </summary>
public sealed class DiagnosticsService(AppDbContext db, ISystemSettingsService settings, ILicenseService license)
{
    public static readonly TimeSpan HeartbeatStaleAfter = TimeSpan.FromMinutes(2);

    public async Task<DiagnosticsDto> GetAsync(CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        var version = Assembly.GetEntryAssembly()?.GetName().Version?.ToString() ?? "unknown";
        var configuration = await settings.GetAsync(cancellationToken);

        bool reachable;
        string? databaseError = null;
        var applied = 0;
        var pending = 0;
        try
        {
            reachable = await db.Database.CanConnectAsync(cancellationToken);
            if (reachable)
            {
                applied = (await db.Database.GetAppliedMigrationsAsync(cancellationToken)).Count();
                pending = (await db.Database.GetPendingMigrationsAsync(cancellationToken)).Count();
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            reachable = false;
            databaseError = exception.GetType().Name;
        }

        var values = await db.Settings.AsNoTracking().Where(x => x.Key.StartsWith("Worker") || x.Key.StartsWith("LastBackup"))
            .ToDictionaryAsync(x => x.Key, x => x.Value, cancellationToken);
        string? Read(string key) => values.TryGetValue(key, out var value) ? value : null;
        DateTimeOffset? ReadTime(string key) => DateTimeOffset.TryParse(Read(key), out var parsed) ? parsed : null;

        var heartbeat = ReadTime("WorkerHeartbeatUtc");
        var lastRun = ReadTime("WorkerLastRunUtc");
        var stale = heartbeat is null || now - heartbeat > HeartbeatStaleAfter;
        var workerStatus = heartbeat is null ? "never started" : stale ? "stale" : "running";

        var outbox = await db.OutboxEvents.AsNoTracking()
            .GroupBy(x => x.Status)
            .Select(group => new { Status = group.Key, Count = group.Count() })
            .ToListAsync(cancellationToken);

        var devices = await db.Devices.AsNoTracking()
            .Select(x => new { x.IsEnabled, x.Status, x.LastSyncAt }).ToListAsync(cancellationToken);

        var status = await license.GetStatusAsync(cancellationToken);
        long? free = null;
        long? total = null;
        try
        {
            var drive = new DriveInfo(Path.GetPathRoot(AppContext.BaseDirectory) ?? "/");
            free = drive.AvailableFreeSpace;
            total = drive.TotalSize;
        }
        catch (IOException) { }

        return new DiagnosticsDto(
            "ok", version, now,
            reachable, applied, pending, databaseError,
            heartbeat, lastRun, stale, workerStatus,
            outbox.FirstOrDefault(x => x.Status == "pending")?.Count ?? 0,
            outbox.FirstOrDefault(x => x.Status == "dead_letter")?.Count ?? 0,
            outbox.Where(x => x.Status != "pending" && x.Status != "processed" && x.Status != "dead_letter").Sum(x => x.Count),
            ReadTime("LastBackupAt"), Read("LastBackupStatus"), Read("LastBackupPath"),
            long.TryParse(Read("LastBackupBytes"), out var bytes) ? bytes : null, Read("LastBackupError"),
            free, total, AppContext.BaseDirectory,
            status.Status, status.DaysRemaining, status.IsReadOnly,
            TimeZoneResolver.TryResolve(configuration.TimeZone, out _, out var zoneId) ? zoneId : configuration.TimeZone,
            configuration.CompanyName,
            devices.Count(x => x.IsEnabled), devices.Count(x => x.Status == "online"),
            devices.Where(x => x.LastSyncAt != null).Select(x => x.LastSyncAt).OrderByDescending(x => x).FirstOrDefault());
    }
}
