using AttendanceSystem.Infrastructure.Realtime;

namespace AttendanceSystem.Worker.Workers;

/// <summary>
/// The worker has no SignalR clients. Cross-process events are persisted to the outbox and dispatched by
/// the API process; this no-op keeps device sync independent of a browser connection.
/// </summary>
public sealed class NullDeviceRealtimeNotifier : IDeviceRealtimeNotifier
{
    public Task NotifyConnectionStateChangedAsync(Guid deviceId, string deviceName, string brand, string state, Guid? eventId = null) => Task.CompletedTask;
    public Task NotifyHealthUpdatedAsync(Guid deviceId, string state, DateTimeOffset? lastSeenAt, DateTimeOffset? lastSynchronizedAt, int consecutiveFailures, DateTimeOffset? nextRetryAt, string? lastError, int recordsRetrieved, int recordsAccepted, Guid? eventId = null) => Task.CompletedTask;
    public Task NotifyDiscoveryStartedAsync(Guid scanId, string initiatedBy) => Task.CompletedTask;
    public Task NotifyDiscoveryProgressAsync(Guid scanId, int progress, int devicesFound, string currentStage) => Task.CompletedTask;
    public Task NotifyDeviceDiscoveredAsync(Guid scanId, string ipAddress, int? port, string? protocol, string? manufacturer, string? model, string? serialNumber, string status) => Task.CompletedTask;
    public Task NotifyDiscoveryCompletedAsync(Guid scanId, int totalDevices, bool success) => Task.CompletedTask;
    public Task NotifySynchronizationStartedAsync(Guid deviceId, string deviceName) => Task.CompletedTask;
    public Task NotifySynchronizationProgressAsync(Guid deviceId, int recordsProcessed, int recordsAccepted, int duplicatesIgnored, int quarantined, string currentStage) => Task.CompletedTask;
    public Task NotifySynchronizationCompletedAsync(Guid deviceId, string deviceName, bool succeeded, int recordsAccepted, int duplicatesIgnored, int quarantined, int failed, string? errorMessage) => Task.CompletedTask;
    public Task NotifySynchronizationFailedAsync(Guid deviceId, string deviceName, string errorMessage) => Task.CompletedTask;
    public Task NotifyAttendanceRecordAcceptedAsync(Guid deviceId, string employeeCode, DateTimeOffset punchTime, string direction, Guid? attendanceLogId) => Task.CompletedTask;
    public Task NotifyNotificationCreatedAsync(Guid notificationId, Guid deviceId, string deviceName, string severity, string title, string message) => Task.CompletedTask;
}