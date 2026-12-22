using AttendanceSystem.Application.Abstractions;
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
    ILogger<AttendanceSnapshotService> logger) : IAttendanceSnapshotService
{
    public async Task<int> CleanupExpiredAsync(CancellationToken cancellationToken = default)
    {
        var settings = await privacy.GetAsync(cancellationToken);
        var cutoff = DateTimeOffset.UtcNow.AddDays(-settings.SnapshotRetentionDays);
        var expired = await db.AttendanceSnapshots.Where(x => x.CapturedAt < cutoff).OrderBy(x => x.CapturedAt).ToListAsync(cancellationToken);
        var removed = 0;
        foreach (var snapshot in expired)
        {
            cancellationToken.ThrowIfCancellationRequested();
            DeleteFile(snapshot.StorageKey);
            db.AttendanceSnapshots.Remove(snapshot);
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
        var snapshot = await db.AttendanceSnapshots.SingleOrDefaultAsync(x => x.Id == snapshotId, cancellationToken);
        if (snapshot is null) return false;
        DeleteFile(snapshot.StorageKey);
        db.AttendanceSnapshots.Remove(snapshot);
        await db.SaveChangesAsync(cancellationToken);
        await audit.LogAsync("attendance_snapshot.delete", "AttendanceSnapshot", snapshotId,
            new { actorUserId, snapshot.AttendanceLogId }, cancellationToken);
        return true;
    }

    private void DeleteFile(string storageKey)
    {
        try
        {
            var root = Path.GetFullPath(ResolveRoot());
            var fullPath = Path.GetFullPath(Path.Combine(root, storageKey));
            var prefix = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
            if (!fullPath.StartsWith(prefix, StringComparison.Ordinal) || !File.Exists(fullPath)) return;
            File.Delete(fullPath);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            logger.LogWarning(exception, "Unable to delete attendance snapshot file");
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
