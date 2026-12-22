using System;
using AttendanceSystem.Realtime.Events;
using AttendanceSystem.Realtime.Hubs;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging;

namespace AttendanceSystem.Infrastructure.Realtime;

public interface IDeviceRealtimeNotifier
{
    Task NotifyConnectionStateChangedAsync(Guid deviceId, string deviceName, string brand, string state, Guid? eventId = null);
    Task NotifyHealthUpdatedAsync(Guid deviceId, string state, DateTimeOffset? lastSeenAt, DateTimeOffset? lastSynchronizedAt, int consecutiveFailures, DateTimeOffset? nextRetryAt, string? lastError, int recordsRetrieved, int recordsAccepted, Guid? eventId = null);
    Task NotifyDiscoveryStartedAsync(Guid scanId, string initiatedBy);
    Task NotifyDiscoveryProgressAsync(Guid scanId, int progress, int devicesFound, string currentStage);
    Task NotifyDeviceDiscoveredAsync(Guid scanId, string ipAddress, int? port, string? protocol, string? manufacturer, string? model, string? serialNumber, string status);
    Task NotifyDiscoveryCompletedAsync(Guid scanId, int totalDevices, bool success);
    Task NotifySynchronizationStartedAsync(Guid deviceId, string deviceName);
    Task NotifySynchronizationProgressAsync(Guid deviceId, int recordsProcessed, int recordsAccepted, int duplicatesIgnored, int quarantined, string currentStage);
    Task NotifySynchronizationCompletedAsync(Guid deviceId, string deviceName, bool succeeded, int recordsAccepted, int duplicatesIgnored, int quarantined, int failed, string? errorMessage);
    Task NotifySynchronizationFailedAsync(Guid deviceId, string deviceName, string errorMessage);
    Task NotifyAttendanceRecordAcceptedAsync(Guid deviceId, string employeeCode, DateTimeOffset punchTime, string direction, Guid? attendanceLogId);
    Task NotifyNotificationCreatedAsync(Guid notificationId, Guid deviceId, string deviceName, string severity, string title, string message);
}

public sealed class DeviceRealtimeNotifier : IDeviceRealtimeNotifier
{
    private readonly IHubContext<DeviceStatusHub, IDeviceStatusClient> _hubContext;
    private readonly ILogger<DeviceRealtimeNotifier> _logger;

    public DeviceRealtimeNotifier(IHubContext<DeviceStatusHub, IDeviceStatusClient> hubContext, ILogger<DeviceRealtimeNotifier> logger)
    {
        _hubContext = hubContext;
        _logger = logger;
    }

    public async Task NotifyConnectionStateChangedAsync(Guid deviceId, string deviceName, string brand, string state, Guid? eventId = null)
    {
        var @event = new DeviceConnectionStateChangedEvent(deviceId, deviceName, brand, state, DateTimeOffset.UtcNow, eventId);
        await _hubContext.Clients.Group($"device:{deviceId}").DeviceConnectionStateChanged(@event);
        await _hubContext.Clients.Group("notifications").DeviceNotificationCreated(
            new DeviceNotificationCreatedEvent(eventId ?? Guid.NewGuid(), deviceId, deviceName, "info", $"Device {state}", $"Device '{deviceName}' is now {state}", DateTimeOffset.UtcNow));
    }

    public async Task NotifyHealthUpdatedAsync(Guid deviceId, string state, DateTimeOffset? lastSeenAt, DateTimeOffset? lastSynchronizedAt, int consecutiveFailures, DateTimeOffset? nextRetryAt, string? lastError, int recordsRetrieved, int recordsAccepted, Guid? eventId = null)
    {
        var @event = new DeviceHealthUpdatedEvent(deviceId, state, lastSeenAt, lastSynchronizedAt, consecutiveFailures, nextRetryAt, lastError, recordsRetrieved, recordsAccepted, eventId);
        await _hubContext.Clients.Group($"device:{deviceId}").DeviceHealthUpdated(@event);
        await _hubContext.Clients.Group("notifications").DeviceHealthUpdated(@event);
    }

    public async Task NotifyDiscoveryStartedAsync(Guid scanId, string initiatedBy)
    {
        var @event = new DeviceDiscoveryStartedEvent(scanId, initiatedBy, DateTimeOffset.UtcNow);
        await _hubContext.Clients.Group("discovery").DeviceDiscoveryStarted(@event);
    }

    public async Task NotifyDiscoveryProgressAsync(Guid scanId, int progress, int devicesFound, string currentStage)
    {
        var @event = new DeviceDiscoveryProgressEvent(scanId, progress, devicesFound, currentStage, DateTimeOffset.UtcNow);
        await _hubContext.Clients.Group("discovery").DeviceDiscoveryProgress(@event);
    }

    public async Task NotifyDeviceDiscoveredAsync(Guid scanId, string ipAddress, int? port, string? protocol, string? manufacturer, string? model, string? serialNumber, string status)
    {
        var @event = new DeviceDiscoveredEvent(scanId, ipAddress, port, protocol, manufacturer, model, serialNumber, status, DateTimeOffset.UtcNow);
        await _hubContext.Clients.Group("discovery").DeviceDiscovered(@event);
    }

    public async Task NotifyDiscoveryCompletedAsync(Guid scanId, int totalDevices, bool success)
    {
        var @event = new DeviceDiscoveryCompletedEvent(scanId, totalDevices, DateTimeOffset.UtcNow, success);
        await _hubContext.Clients.Group("discovery").DeviceDiscoveryCompleted(@event);
    }

    public async Task NotifySynchronizationStartedAsync(Guid deviceId, string deviceName)
    {
        var @event = new DeviceSynchronizationStartedEvent(deviceId, deviceName, DateTimeOffset.UtcNow);
        await _hubContext.Clients.Group($"device:{deviceId}").DeviceSynchronizationStarted(@event);
        await _hubContext.Clients.Group("notifications").DeviceSynchronizationStarted(@event);
    }

    public async Task NotifySynchronizationProgressAsync(Guid deviceId, int recordsProcessed, int recordsAccepted, int duplicatesIgnored, int quarantined, string currentStage)
    {
        var @event = new DeviceSynchronizationProgressEvent(deviceId, recordsProcessed, recordsAccepted, duplicatesIgnored, quarantined, currentStage, DateTimeOffset.UtcNow);
        await _hubContext.Clients.Group($"device:{deviceId}").DeviceSynchronizationProgress(@event);
        await _hubContext.Clients.Group("notifications").DeviceSynchronizationProgress(@event);
    }

    public async Task NotifySynchronizationCompletedAsync(Guid deviceId, string deviceName, bool succeeded, int recordsAccepted, int duplicatesIgnored, int quarantined, int failed, string? errorMessage)
    {
        var @event = new DeviceSynchronizationCompletedEvent(deviceId, deviceName, succeeded, recordsAccepted, duplicatesIgnored, quarantined, failed, errorMessage, DateTimeOffset.UtcNow);
        await _hubContext.Clients.Group($"device:{deviceId}").DeviceSynchronizationCompleted(@event);
        await _hubContext.Clients.Group("notifications").DeviceSynchronizationCompleted(@event);

        if (!succeeded)
        {
            await _hubContext.Clients.Group("notifications").DeviceNotificationCreated(
                new DeviceNotificationCreatedEvent(Guid.NewGuid(), deviceId, deviceName, "error", "Synchronization Failed", $"Device '{deviceName}': {errorMessage ?? "Unknown error"}", DateTimeOffset.UtcNow));
        }
    }

    public async Task NotifySynchronizationFailedAsync(Guid deviceId, string deviceName, string errorMessage)
    {
        var @event = new DeviceSynchronizationFailedEvent(deviceId, deviceName, errorMessage, DateTimeOffset.UtcNow);
        await _hubContext.Clients.Group($"device:{deviceId}").DeviceSynchronizationFailed(@event);
        await _hubContext.Clients.Group("notifications").DeviceSynchronizationFailed(@event);
        await _hubContext.Clients.Group("notifications").DeviceNotificationCreated(
            new DeviceNotificationCreatedEvent(Guid.NewGuid(), deviceId, deviceName, "error", "Synchronization Error", $"Device '{deviceName}': {errorMessage}", DateTimeOffset.UtcNow));
    }

    public async Task NotifyAttendanceRecordAcceptedAsync(Guid deviceId, string employeeCode, DateTimeOffset punchTime, string direction, Guid? attendanceLogId)
    {
        var @event = new AttendanceRecordAcceptedEvent(deviceId, employeeCode, punchTime, direction, attendanceLogId);
        await _hubContext.Clients.Group($"device:{deviceId}").AttendanceRecordAccepted(@event);
    }

    public async Task NotifyNotificationCreatedAsync(Guid notificationId, Guid deviceId, string deviceName, string severity, string title, string message)
    {
        var @event = new DeviceNotificationCreatedEvent(notificationId, deviceId, deviceName, severity, title, message, DateTimeOffset.UtcNow);
        await _hubContext.Clients.Group($"device:{deviceId}").DeviceNotificationCreated(@event);
        await _hubContext.Clients.Group("notifications").DeviceNotificationCreated(@event);
    }
}
