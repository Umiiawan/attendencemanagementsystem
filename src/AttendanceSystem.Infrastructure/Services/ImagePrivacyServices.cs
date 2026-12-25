using AttendanceSystem.Application.Abstractions;
using AttendanceSystem.Application.DTOs.Attendance;
using AttendanceSystem.DAL.Drivers;
using AttendanceSystem.Infrastructure.Security;
using SkiaSharp;
using AttendanceSystem.Application.DTOs.Images;
using AttendanceSystem.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AttendanceSystem.Infrastructure.Services;

public sealed class ImagePrivacySettingsService(AppDbContext db, IAuditService audit) : IImagePrivacySettingsService
{
    public async Task<ImagePrivacySettingsDto> GetAsync(CancellationToken cancellationToken = default)
    {
        var setting = await db.ImagePrivacySettings.AsNoTracking().SingleOrDefaultAsync(x => x.Id == 1, cancellationToken);
        if (setting is null)
        {
            setting = new AppImagePrivacySetting { Id = 1, UpdatedAt = DateTimeOffset.UtcNow };
            db.ImagePrivacySettings.Add(setting);
            await db.SaveChangesAsync(cancellationToken);
        }
        return ToDto(setting);
    }

    public async Task<ImagePrivacySettingsDto> SaveAsync(SaveImagePrivacySettingsRequest request, CancellationToken cancellationToken = default)
    {
        if (request.SnapshotRetentionDays is < 1 or > 3650)
            throw new ArgumentOutOfRangeException(nameof(request), "Snapshot retention must be between 1 and 3650 days.");
        var setting = await db.ImagePrivacySettings.SingleOrDefaultAsync(x => x.Id == 1, cancellationToken);
        if (setting is null)
        {
            setting = new AppImagePrivacySetting { Id = 1 };
            db.ImagePrivacySettings.Add(setting);
        }
        setting.SnapshotCollectionEnabled = request.SnapshotCollectionEnabled;
        setting.SnapshotRetentionDays = request.SnapshotRetentionDays;
        setting.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
        await audit.LogAsync("image_privacy.settings.update", "ImagePrivacySettings", null,
            new { setting.SnapshotCollectionEnabled, setting.SnapshotRetentionDays }, cancellationToken);
        return ToDto(setting);
    }

    private static ImagePrivacySettingsDto ToDto(AppImagePrivacySetting setting)
        => new(setting.SnapshotCollectionEnabled, setting.SnapshotRetentionDays, setting.UpdatedAt);
}

public sealed class AttendanceSnapshotService(
    AppDbContext db,
    IConfiguration configuration,
    IHostEnvironment environment,
    IImagePrivacySettingsService privacy,
    IAuditService audit,
    ILogger<AttendanceSnapshotService> logger, DeviceCredentialResolver credentials, AttendanceSystem.Application.DTOs.Notifications.IDeviceNotificationService notifications) : IAttendanceSnapshotService
{
    public async Task RetrievePendingAsync(CancellationToken ct)
    {
        var policy = await privacy.GetAsync(ct);
        if (!policy.SnapshotCollectionEnabled) return;
        var now = DateTimeOffset.UtcNow;
        var cutoff = now.AddDays(-policy.SnapshotRetentionDays);
        var due = await db.AttendanceSnapshots.AsNoTracking()
            .Where(x => x.SourceUrl != null && x.NextAttemptAt <= now && x.Attempts < 3 && x.CapturedAt >= cutoff && x.DeviceId != null)
            .OrderBy(x => x.NextAttemptAt).Take(8).Select(x => new { x.Id, x.DeviceId }).ToListAsync(ct);
        foreach (var item in due)
        {
            await using var gate = await DeviceFleetOperation.TryAcquireAsync(db, item.DeviceId!.Value, ct);
            if (gate is null) continue;
            var row = await db.AttendanceSnapshots.SingleOrDefaultAsync(x => x.Id == item.Id, ct);
            if (row?.SourceUrl is null || row.Attempts >= 3 || row.NextAttemptAt > DateTimeOffset.UtcNow) continue;
            var device = await db.Devices.AsNoTracking().SingleOrDefaultAsync(x => x.Id == item.DeviceId && x.IsEnabled && x.Brand == "hikvision", ct);
            if (device is null) continue;
            // Commit attempt before I/O: interruption cannot produce unbounded retries.
            row.Attempts++;
            row.NextAttemptAt = DateTimeOffset.UtcNow.AddMinutes(row.Attempts * 2);
            await db.SaveChangesAsync(ct);
            string? path = null;
            try
            {
                var bytes = await HikvisionEventPicture.DownloadAsync(credentials.Connection(device), row.SourceUrl, ct);
                if (bytes is null) continue;
                using var input = new SKMemoryStream(bytes);
                using var codec = SKCodec.Create(input);
                if (codec is null || codec.Info.Width is < 1 or > 4096 || codec.Info.Height is < 1 or > 4096 ||
                    codec.EncodedFormat is not (SKEncodedImageFormat.Jpeg or SKEncodedImageFormat.Png or SKEncodedImageFormat.Webp)) continue;
                using var bitmap = SKBitmap.Decode(bytes);
                if (bitmap is null) continue;
                using var image = SKImage.FromBitmap(bitmap);
                using var encoded = image.Encode(SKEncodedImageFormat.Jpeg, 92);
                if (encoded is null || encoded.Size > 5 * 1024 * 1024) continue;
                // Recheck policy after network I/O. No source URL or image bytes in audit/outbox.
                if (!(await privacy.GetAsync(ct)).SnapshotCollectionEnabled) continue;
                var root = Path.GetFullPath(ResolveRoot());
                Directory.CreateDirectory(root);
                if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(root, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                if ((File.GetAttributes(root) & FileAttributes.ReparsePoint) != 0) continue;
                var key = row.Id.ToString("N") + ".jpg";
                path = Path.Combine(root, key);
                var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Options = FileOptions.Asynchronous };
                    if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
                    await using (var stream = new FileStream(temporary, options))
                        await stream.WriteAsync(encoded.ToArray(), ct);
                    File.Move(temporary, path, true);
                }
                finally { if (File.Exists(temporary)) File.Delete(temporary); }
                row.StorageKey = key; row.ContentType = "image/jpeg"; row.SourceUrl = null; row.NextAttemptAt = null;
                db.OutboxEvents.Add(OutboxEventFactory.Create("AttendanceSnapshotAvailable", eventId => new { AttendanceLogId = row.AttendanceLogId, EventId = eventId }));
                await db.SaveChangesAsync(ct);
                path = null;
                await audit.LogAsync("attendance_snapshot.capture", "AttendanceSnapshot", row.Id, new { row.AttendanceLogId, row.DeviceId }, ct);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                logger.LogWarning("Event snapshot retrieval failed for {SnapshotId}: {FailureType}", row.Id, ex.GetType().Name);
                if (path is not null && File.Exists(path)) File.Delete(path);
                db.ChangeTracker.Clear();
            }
            finally
            {
                if (row.Attempts >= 3 && row.SourceUrl is not null && !ct.IsCancellationRequested)
                {
                    // Failed jobs remain as dedup tombstones until retention cleanup.
                    var failed = await db.AttendanceSnapshots.SingleOrDefaultAsync(x => x.Id == item.Id, ct);
                    if (failed is not null && failed.StorageKey == "") { failed.SourceUrl = null; failed.NextAttemptAt = null; await db.SaveChangesAsync(ct);
                        await notifications.CreateAsync(new("attendance_snapshot_unavailable", "warning", "Attendance snapshot unavailable",
                            "A device event image could not be retrieved after three attempts. The attendance record is retained.",
                            device.Id, device.Name, failed.AttendanceLogId, $"snapshot-failure:{device.Id}", TimeSpan.FromHours(1)), ct); }
                }
            }
        }
    }

    public async Task<Stream?> GetAsync(Guid id, CancellationToken ct)
    {
        var policy = await privacy.GetAsync(ct);
        var cutoff = DateTimeOffset.UtcNow.AddDays(-policy.SnapshotRetentionDays);
        var row = await db.AttendanceSnapshots.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id && x.StorageKey != "" && x.SourceUrl == null && x.CapturedAt >= cutoff, ct);
        if (row is null || row.StorageKey != row.Id.ToString("N") + ".jpg") return null;
        var root = Path.GetFullPath(ResolveRoot());
        var path = Path.Combine(root, row.StorageKey);
        if (!File.Exists(path) || (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0 ||
            (File.GetAttributes(root) & FileAttributes.ReparsePoint) != 0) return null;
        await audit.LogAsync("attendance_snapshot.view", "AttendanceSnapshot", id, new { row.AttendanceLogId }, ct);
        return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
    }

    public async Task<int> CleanupExpiredAsync(CancellationToken cancellationToken = default)
    {
        var settings = await privacy.GetAsync(cancellationToken);
        var cutoff = DateTimeOffset.UtcNow.AddDays(-settings.SnapshotRetentionDays);
        var expired = await db.AttendanceSnapshots.AsNoTracking().Where(x => x.CapturedAt < cutoff).OrderBy(x => x.CapturedAt).Take(500).ToListAsync(cancellationToken);
        var removed = 0;
        foreach (var snapshot in expired)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await using var gate = snapshot.DeviceId is Guid deviceId ? await DeviceFleetOperation.TryAcquireAsync(db, deviceId, cancellationToken) : null;
            if (snapshot.DeviceId != null && gate is null) continue;
            var current = await db.AttendanceSnapshots.SingleOrDefaultAsync(x => x.Id == snapshot.Id, cancellationToken);
            if (current is null || !DeleteFile(string.IsNullOrEmpty(current.StorageKey) ? current.Id.ToString("N") + ".jpg" : current.StorageKey)) continue;
            db.AttendanceSnapshots.Remove(current);
            await db.SaveChangesAsync(cancellationToken);
            removed++;
        }
        if (removed > 0)
        {
            await db.SaveChangesAsync(cancellationToken);
            await audit.LogAsync("attendance_snapshot.retention_cleanup", "AttendanceSnapshot", null, new { removed, cutoff }, cancellationToken);
            logger.LogInformation("Removed {Count} expired attendance snapshot metadata rows", removed);
        }
        return removed;
    }

    public async Task<bool> DeleteAsync(Guid snapshotId, Guid? actorUserId, CancellationToken cancellationToken = default)
    {
        var observed = await db.AttendanceSnapshots.AsNoTracking().SingleOrDefaultAsync(x => x.Id == snapshotId, cancellationToken);
        if (observed is null) return false;
        await using var gate = observed.DeviceId is Guid deviceId ? await DeviceFleetOperation.TryAcquireAsync(db, deviceId, cancellationToken) : null;
        if (observed.DeviceId != null && gate is null) return false;
        var snapshot = await db.AttendanceSnapshots.SingleOrDefaultAsync(x => x.Id == snapshotId, cancellationToken);
        if (snapshot is null || !DeleteFile(string.IsNullOrEmpty(snapshot.StorageKey) ? snapshot.Id.ToString("N") + ".jpg" : snapshot.StorageKey)) return false;
        snapshot.StorageKey = ""; snapshot.ContentType = ""; snapshot.SourceUrl = null; snapshot.NextAttemptAt = null; snapshot.Attempts = 3;
        await db.SaveChangesAsync(cancellationToken);
        await audit.LogAsync("attendance_snapshot.delete", "AttendanceSnapshot", snapshotId,
            new { actorUserId, snapshot.AttendanceLogId }, cancellationToken);
        return true;
    }

    private bool DeleteFile(string storageKey)
    {
        try
        {
            if (string.IsNullOrEmpty(storageKey)) return true;
            var root = Path.GetFullPath(ResolveRoot());
            var fullPath = Path.GetFullPath(Path.Combine(root, storageKey));
            var prefix = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
            if (!fullPath.StartsWith(prefix, StringComparison.Ordinal)) return false;
            if (File.Exists(fullPath)) File.Delete(fullPath);
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            logger.LogWarning("Unable to delete attendance snapshot file: {Type}", exception.GetType().Name);
            return false;
        }
    }

    private string ResolveRoot()
    {
        var configured = configuration["AttendanceSnapshotStorage:Path"];
        if (!string.IsNullOrWhiteSpace(configured))
            return Path.IsPathRooted(configured) ? configured : Path.Combine(environment.ContentRootPath, configured);
        return Path.Combine(environment.ContentRootPath, "attendance_snapshots");
    }
}
