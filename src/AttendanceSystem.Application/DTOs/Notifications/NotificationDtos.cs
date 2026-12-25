using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace AttendanceSystem.Application.DTOs.Notifications;

public static class NotificationCategories
{
    public const string DeviceDisconnected = "device_disconnected";
    public const string DeviceReconnected = "device_reconnected";
    public const string AuthenticationFailure = "authentication_failure";
    public const string RepeatedConnectionFailure = "repeated_connection_failure";
    public const string SynchronizationFailure = "synchronization_failure";
    public const string AttendanceRecoveryGap = "attendance_recovery_gap";
    public const string MiddlewareUnavailable = "middleware_unavailable";
    public const string NetworkConfigurationRequired = "network_configuration_required";
    public const string DeviceIdentityMismatch = "device_identity_mismatch";
    public const string DiscoveredDeviceApproval = "discovered_device_approval";
}

public sealed record DeviceNotificationDto(
    Guid Id,
    Guid? DeviceId,
    string? DeviceName,
    string Category,
    string Severity,
    string Title,
    string Message,
    DateTimeOffset CreatedAt,
    Guid? EventId,
    DateTimeOffset? ResolvedAt,
    bool IsRead,
    DateTimeOffset? ReadAt,
    DateTimeOffset? AcknowledgedAt = null);

public sealed record DeviceNotificationPage(
    IReadOnlyList<DeviceNotificationDto> Items,
    int Total,
    int Page,
    int PageSize,
    int UnreadCount);

public sealed record DeviceNotificationCreate(
    string Category,
    string Severity,
    string Title,
    string Message,
    Guid? DeviceId = null,
    string? DeviceName = null,
    Guid? EventId = null,
    string? DedupKey = null,
    TimeSpan? DedupWindow = null);

public interface IDeviceNotificationService
{
    Task<DeviceNotificationDto?> CreateAsync(DeviceNotificationCreate request, CancellationToken cancellationToken = default);
    Task<DeviceNotificationPage> ListAsync(Guid userId, int page, int pageSize, string? severity, Guid? deviceId, bool? unreadOnly, string? category, CancellationToken cancellationToken = default);
    Task<int> UnreadCountAsync(Guid userId, CancellationToken cancellationToken = default);
    Task<bool> MarkReadAsync(Guid userId, Guid notificationId, CancellationToken cancellationToken = default);
    Task<bool> AcknowledgeAsync(Guid userId, Guid notificationId, CancellationToken cancellationToken = default);
    Task<int> MarkAllReadAsync(Guid userId, string? severity, Guid? deviceId, CancellationToken cancellationToken = default, string? category = null);
}
