using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using AttendanceSystem.Realtime.Events;
using AttendanceSystem.Application.Security;

namespace AttendanceSystem.Realtime.Hubs;

public interface IDeviceStatusClient
{
    Task DeviceStatusChanged(Guid deviceId, string status, Guid? eventId = null);
    Task DeviceError(Guid deviceId, string message, Guid? eventId = null);
    Task LicenseStatusChanged(string status, int daysRemaining, Guid? eventId = null);

    Task DeviceConnectionStateChanged(DeviceConnectionStateChangedEvent @event);
    Task DeviceHealthUpdated(DeviceHealthUpdatedEvent @event);
    Task DeviceDiscoveryStarted(DeviceDiscoveryStartedEvent @event);
    Task DeviceDiscoveryProgress(DeviceDiscoveryProgressEvent @event);
    Task DeviceDiscovered(DeviceDiscoveredEvent @event);
    Task DeviceDiscoveryCompleted(DeviceDiscoveryCompletedEvent @event);
    Task DeviceSynchronizationStarted(DeviceSynchronizationStartedEvent @event);
    Task DeviceSynchronizationProgress(DeviceSynchronizationProgressEvent @event);
    Task DeviceSynchronizationCompleted(DeviceSynchronizationCompletedEvent @event);
    Task DeviceSynchronizationFailed(DeviceSynchronizationFailedEvent @event);
    Task AttendanceRecordAccepted(AttendanceRecordAcceptedEvent @event);
    Task DeviceNotificationCreated(DeviceNotificationCreatedEvent @event);
}

[Authorize]
public sealed class DeviceStatusHub : RoleGroupHub<IDeviceStatusClient>
{
    [Authorize(Policy = PermissionPolicies.NotificationsView)]
    public async Task SubscribeToDevice(Guid deviceId)
    {
        await Groups.AddToGroupAsync(Context.ConnectionId, $"device:{deviceId}");
    }

    public async Task UnsubscribeFromDevice(Guid deviceId)
    {
        await Groups.RemoveFromGroupAsync(Context.ConnectionId, $"device:{deviceId}");
    }

    [Authorize(Policy = PermissionPolicies.DevicesDiscovery)]
    public async Task SubscribeToDiscovery()
    {
        await Groups.AddToGroupAsync(Context.ConnectionId, "discovery");
    }

    public async Task UnsubscribeFromDiscovery()
    {
        await Groups.RemoveFromGroupAsync(Context.ConnectionId, "discovery");
    }

    [Authorize(Policy = PermissionPolicies.NotificationsView)]
    public async Task SubscribeToNotifications()
    {
        await Groups.AddToGroupAsync(Context.ConnectionId, "notifications");
    }

    public async Task UnsubscribeFromNotifications()
    {
        await Groups.RemoveFromGroupAsync(Context.ConnectionId, "notifications");
    }
}
