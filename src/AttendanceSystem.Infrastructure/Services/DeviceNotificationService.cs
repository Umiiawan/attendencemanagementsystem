using AttendanceSystem.Application.DTOs.Notifications;
using AttendanceSystem.Infrastructure.Persistence;
using AttendanceSystem.Realtime.Events;
using Microsoft.EntityFrameworkCore;

namespace AttendanceSystem.Infrastructure.Services;

public sealed class DeviceNotificationService(AppDbContext db) : IDeviceNotificationService
{
    public static readonly string[] OperationalFailureCategories = [
        NotificationCategories.DeviceDisconnected, NotificationCategories.AuthenticationFailure,
        NotificationCategories.RepeatedConnectionFailure, NotificationCategories.SynchronizationFailure,
        NotificationCategories.NetworkConfigurationRequired, NotificationCategories.MiddlewareUnavailable];
    private static readonly HashSet<string> Severities = new(StringComparer.OrdinalIgnoreCase) { "info", "warning", "critical" };

    public async Task<DeviceNotificationDto?> CreateAsync(DeviceNotificationCreate request, CancellationToken cancellationToken = default)
    {
        var category = Truncate(request.Category.Trim(), 60);
        if (category.Length == 0) throw new ArgumentException("Notification category is required.", nameof(request));
        var severity = Severities.Contains(request.Severity) ? request.Severity.ToLowerInvariant() : "info";
        var title = Truncate(string.IsNullOrWhiteSpace(request.Title) ? category : request.Title.Trim(), 200);
        var message = Truncate(request.Message.Trim(), 1000);
        var now = DateTimeOffset.UtcNow;
        var window = request.DedupWindow ?? TimeSpan.FromMinutes(10);
        var cutoff = now - window;

        var untilResolved = OperationalFailureCategories.Contains(category);
        var duplicate = request.DedupKey is not null
            ? await db.DeviceNotifications.AnyAsync(x => x.DedupKey == request.DedupKey && x.ResolvedAt == null && (untilResolved || x.CreatedAt >= cutoff), cancellationToken)
            : request.DeviceId.HasValue && await db.DeviceNotifications.AnyAsync(x =>
                x.DeviceId == request.DeviceId && x.Category == category && x.ResolvedAt == null && (untilResolved || x.CreatedAt >= cutoff), cancellationToken);
        if (duplicate) return null;

        var notification = new AppDeviceNotification
        {
            Id = Guid.NewGuid(),
            DeviceId = request.DeviceId,
            DeviceName = string.IsNullOrWhiteSpace(request.DeviceName) ? null : Truncate(request.DeviceName.Trim(), 100),
            Category = category,
            Severity = severity,
            Title = title,
            Message = message,
            CreatedAt = now,
            EventId = request.EventId,
            DedupKey = string.IsNullOrWhiteSpace(request.DedupKey) ? null : Truncate(request.DedupKey.Trim(), 200)
        };
        db.DeviceNotifications.Add(notification);
        db.OutboxEvents.Add(OutboxEventFactory.Create("DeviceNotificationCreated", eventId =>
            new DeviceNotificationCreatedEvent(notification.Id, notification.DeviceId ?? Guid.Empty,
                notification.DeviceName ?? "System", notification.Severity, notification.Title,
                notification.Message, notification.CreatedAt) { EventId = eventId }));
        await db.SaveChangesAsync(cancellationToken);
        return ToDto(notification, false, null);
    }

    public async Task<DeviceNotificationPage> ListAsync(Guid userId, int page, int pageSize, string? severity, Guid? deviceId, bool? unreadOnly, string? category, CancellationToken cancellationToken = default)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);
        var baseQuery = db.DeviceNotifications.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(severity)) { var value = severity.Trim().ToLowerInvariant(); baseQuery = baseQuery.Where(x => x.Severity == value); }
        if (deviceId.HasValue) baseQuery = baseQuery.Where(x => x.DeviceId == deviceId);
        if (!string.IsNullOrWhiteSpace(category)) { var value = category.Trim(); baseQuery = baseQuery.Where(x => x.Category == value); }
        var unreadCount = await baseQuery.CountAsync(x => !db.DeviceNotificationReads.Any(r => r.NotificationId == x.Id && r.UserId == userId), cancellationToken);
        var query = unreadOnly == true
            ? baseQuery.Where(x => !db.DeviceNotificationReads.Any(r => r.NotificationId == x.Id && r.UserId == userId))
            : baseQuery;
        var total = await query.CountAsync(cancellationToken);
        var rows = await query.OrderByDescending(x => x.CreatedAt).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(cancellationToken);
        var ids = rows.Select(x => x.Id).ToArray();
        var reads = ids.Length == 0
            ? new Dictionary<Guid, DateTimeOffset>()
            : await db.DeviceNotificationReads.AsNoTracking().Where(x => x.UserId == userId && ids.Contains(x.NotificationId))
                .ToDictionaryAsync(x => x.NotificationId, x => x.ReadAt, cancellationToken);
        var items = rows.Select(x => ToDto(x, reads.TryGetValue(x.Id, out var readAt), readAt)).ToList();
        return new(items, total, page, pageSize, unreadCount);
    }

    public Task<int> UnreadCountAsync(Guid userId, CancellationToken cancellationToken = default)
        => db.DeviceNotifications.CountAsync(x => !db.DeviceNotificationReads.Any(r => r.NotificationId == x.Id && r.UserId == userId), cancellationToken);

    public async Task<bool> MarkReadAsync(Guid userId, Guid notificationId, CancellationToken cancellationToken = default)
    {
        if (!await db.DeviceNotifications.AnyAsync(x => x.Id == notificationId, cancellationToken)) return false;
        if (await db.DeviceNotificationReads.AnyAsync(x => x.UserId == userId && x.NotificationId == notificationId, cancellationToken)) return true;
        db.DeviceNotificationReads.Add(new AppDeviceNotificationRead { NotificationId = notificationId, UserId = userId, ReadAt = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<int> MarkAllReadAsync(Guid userId, string? severity, Guid? deviceId, CancellationToken cancellationToken = default, string? category = null)
    {
        var query = db.DeviceNotifications.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(severity)) { var value = severity.Trim().ToLowerInvariant(); query = query.Where(x => x.Severity == value); }
        if (deviceId.HasValue) query = query.Where(x => x.DeviceId == deviceId);
        if (!string.IsNullOrWhiteSpace(category)) query = query.Where(x => x.Category == category);
        var ids = await query.Select(x => x.Id).ToListAsync(cancellationToken);
        if (ids.Count == 0) return 0;
        var already = await db.DeviceNotificationReads.AsNoTracking()
            .Where(x => x.UserId == userId && ids.Contains(x.NotificationId))
            .Select(x => x.NotificationId).ToListAsync(cancellationToken);
        var missing = ids.Except(already).ToArray();
        if (missing.Length == 0) return 0;
        var now = DateTimeOffset.UtcNow;
        db.DeviceNotificationReads.AddRange(missing.Select(id => new AppDeviceNotificationRead { NotificationId = id, UserId = userId, ReadAt = now }));
        await db.SaveChangesAsync(cancellationToken);
        return missing.Length;
    }

    public async Task<bool> AcknowledgeAsync(Guid userId, Guid notificationId, CancellationToken cancellationToken = default)
    {
        var row = await db.DeviceNotifications.SingleOrDefaultAsync(x => x.Id == notificationId, cancellationToken);
        if (row is null) return false;
        if (row.AcknowledgedAt.HasValue) return true;
        row.AcknowledgedAt = DateTimeOffset.UtcNow;
        row.AcknowledgedBy = userId;
        db.AuditLogs.Add(new AppAuditLog { Id = Guid.NewGuid(), UserId = userId, Action = "device.notification.acknowledge",
            EntityType = "DeviceNotification", EntityId = notificationId, CreatedAt = DateTime.UtcNow });
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }

    private static DeviceNotificationDto ToDto(AppDeviceNotification x, bool isRead, DateTimeOffset? readAt)
        => new(x.Id, x.DeviceId, x.DeviceName, x.Category, x.Severity, x.Title, x.Message, x.CreatedAt, x.EventId, x.ResolvedAt, isRead, readAt, x.AcknowledgedAt);

    private static string Truncate(string value, int max) => value.Length <= max ? value : value[..max];
}
