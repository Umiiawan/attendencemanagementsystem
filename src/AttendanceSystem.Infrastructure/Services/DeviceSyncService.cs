using System.Globalization;
using AttendanceSystem.Application.DTOs.Devices;
using AttendanceSystem.Application.Licensing;
using AttendanceSystem.Application.Services;
using AttendanceSystem.Application.Settings;
using AttendanceSystem.Application.DTOs.Notifications;
using AttendanceSystem.DAL;
using AttendanceSystem.Infrastructure.Persistence;
using AttendanceSystem.Infrastructure.Realtime;
using AttendanceSystem.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace AttendanceSystem.Infrastructure.Services;

/// <summary>
/// One synchronization pass for one device: pull punches, pull access events, persist idempotently, advance the
/// cursor only after successful persistence, and record outcome/backoff state. Shared by the background worker
/// and the manual synchronization endpoint so both behave identically.
/// </summary>
public sealed class DeviceSyncService(
    AppDbContext db,
    IDeviceConnectionManager connections,
    DeviceCredentialResolver credentials,
    IPunchProcessor processor,
    DoorEventIngestionService doorEvents,
    ILicenseEnforcement license,
    ISystemSettingsService settings,
    IDeviceRealtimeNotifier realtimeNotifier,
    IDeviceNotificationService notifications,
    ILogger<DeviceSyncService> logger)
{
    public async Task<DeviceSyncResultDto> SyncAsync(Guid deviceId, CancellationToken cancellationToken)
    {
        var device = await db.Devices.SingleOrDefaultAsync(x => x.Id == deviceId, cancellationToken);
        if (device is null)
            return new(deviceId, false, DeviceErrorCode.InvalidResponse, "Device was not found.", 0, 0, 0, 0, DateTimeOffset.UtcNow);

        var previousStatus = device.Status;
        var previousFailures = device.ConsecutiveFailures;
        var attemptStartedAt = DateTimeOffset.UtcNow;
        device.LastAttemptAt = DateTimeOffset.UtcNow;
        if (!device.IsEnabled)
        {
            await SaveAttemptAsync(device, previousStatus, previousFailures, false, DeviceErrorCode.UnsupportedOperation, "Device is disabled.", cancellationToken);
            return new(deviceId, false, DeviceErrorCode.UnsupportedOperation, "Device is disabled.", 0, 0, 0, 0, DateTimeOffset.UtcNow);
        }

        var enforcement = await license.GetAsync(cancellationToken);
        if (!enforcement.AllowPassiveIngestion)
            return new(deviceId, false, DeviceErrorCode.Rejected, "License policy blocks synchronization.", 0, 0, 0, 0, DateTimeOffset.UtcNow);

        var configuration = await settings.GetAsync(cancellationToken);
        var connection = credentials.Connection(device);
        ConnectedDevice? connected;
        string connectMessage;
        try
        {
            (connected, connectMessage) = await connections.GetOrConnectAsync(device.Id, device.Brand, connection, cancellationToken);
        }
        catch (InvalidOperationException exception)
        {
            logger.LogWarning(exception, "Device {DeviceId} authentication failed", device.Id);
            const string safeMessage = "Device authentication failed. Verify the stored credentials.";
            QueueSyncFailed(device, safeMessage);
            QueueSyncCompleted(device, false, 0, 0, safeMessage, attemptStartedAt);
            await SaveAttemptAsync(device, previousStatus, previousFailures, false, DeviceErrorCode.InvalidCredentials, safeMessage, cancellationToken);
            return new(deviceId, false, DeviceErrorCode.InvalidCredentials, exception.Message, 0, 0, 0, 0, DateTimeOffset.UtcNow);
        }

        if (connected is null)
        {
            const string safeMessage = "Device is unreachable on the current network. Check the device address and network configuration.";
            QueueSyncFailed(device, safeMessage);
            QueueSyncCompleted(device, false, 0, 0, safeMessage, attemptStartedAt);
            await SaveAttemptAsync(device, previousStatus, previousFailures, false, DeviceErrorCode.NetworkUnreachable, safeMessage, cancellationToken);
            return new(deviceId, false, DeviceErrorCode.NetworkUnreachable, connectMessage, 0, 0, 0, 0, DateTimeOffset.UtcNow);
        }

        var since = ParseCursor(device.SyncCursor)
            ?? device.LastSyncAt
            ?? DateTimeOffset.UtcNow.AddHours(-Math.Clamp(configuration.InitialPunchLookbackHours, 1, 720));

        var punches = 0;
        var quarantined = 0;
        DeviceErrorCode code = DeviceErrorCode.None;
        var message = "Synchronization completed.";

        try
        {
            QueueSyncStarted(device);
            await db.SaveChangesAsync(cancellationToken);

            var pulled = await connected.Driver.PullPunchesAsync(connected.Connection, since, cancellationToken);
            if (pulled.Succeeded)
            {
                var records = pulled.Punches
                    .Select(x => new Application.DTOs.Attendance.PunchRecord(x.EmployeeCode, x.PunchTime, x.VerificationType,
                        x.Direction, x.DoorId, x.RawPayload, x.VendorEventId))
                    .ToArray();

                punches = pulled.Punches.Count;
                var accepted = 0;
                for (int i = 0; i < records.Length; i++)
                {
                    var result = await processor.StoreAndProcessAsync(device.Id, [records[i]], cancellationToken);
                    accepted += result;
                }

                if (pulled.Punches.Count > 0)
                    device.SyncCursor = pulled.Punches.Max(x => x.PunchTime).ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);
            }
            else
            {
                code = pulled.Code;
                message = pulled.Message;
            }

            var accessEvents = await connected.Driver.PullAccessEventsAsync(connected.Connection, since, cancellationToken);
            var doorStored = 0;
            if (accessEvents.Succeeded)
            {
                var ingestion = await doorEvents.StoreAsync(device.Id, accessEvents.Events, cancellationToken);
                doorStored = ingestion.Stored;
            }
            else if (!accessEvents.IsSupported)
            {
                // A device may expose attendance but no access-control event stream (ZKTeco). That is not a failure.
            }
            else if (code == DeviceErrorCode.None)
            {
                code = accessEvents.Code;
                message = accessEvents.Message;
            }

            var succeeded = code == DeviceErrorCode.None;
            device.LastSeenAt = DateTime.UtcNow;
            device.LastConnectedAt = DateTime.UtcNow;
            if (succeeded) device.LastSyncAt = DateTimeOffset.UtcNow;
            QueueSyncCompleted(device, succeeded, punches, quarantined, succeeded ? null : message, attemptStartedAt);
            if (!succeeded) QueueSyncFailed(device, message);
            await SaveAttemptAsync(device, previousStatus, previousFailures, succeeded, code, message, cancellationToken);

            if (succeeded)
                logger.LogInformation("Device {DeviceId} synchronized: {Punches} punches, {DoorEvents} access events", device.Id, punches, doorStored);
            else
                logger.LogWarning("Device {DeviceId} synchronized with errors: {Code} {Message}", device.Id, code, message);

            return new(deviceId, succeeded, code, message, punches, doorStored, quarantined, device.ConsecutiveFailures, DateTimeOffset.UtcNow);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            connections.Invalidate(device.Id);
            logger.LogWarning(exception, "Device {DeviceId} synchronization failed", device.Id);
            QueueSyncFailed(device, "Device synchronization failed.");
            QueueSyncCompleted(device, false, punches, quarantined, "Device synchronization failed.", attemptStartedAt);
            await SaveAttemptAsync(device, previousStatus, previousFailures, false, DeviceErrorCode.NetworkUnreachable, "Device synchronization failed.", cancellationToken);
            return new(deviceId, false, DeviceErrorCode.NetworkUnreachable, "Device synchronization failed.", punches, 0, 0, 0, DateTimeOffset.UtcNow);
        }
    }

    /// <summary>Backoff: 2^failures × interval, capped at 30 minutes. Success resets the counter.</summary>
    public static TimeSpan NextDelay(int consecutiveFailures, int intervalSeconds)
    {
        var interval = TimeSpan.FromSeconds(Math.Clamp(intervalSeconds, 1, 3600));
        if (consecutiveFailures <= 0) return interval;
        var multiplier = Math.Pow(2, Math.Min(consecutiveFailures, 6));
        return TimeSpan.FromSeconds(Math.Min(TimeSpan.FromMinutes(30).TotalSeconds, interval.TotalSeconds * multiplier));
    }

    private async Task SaveAttemptAsync(AppDevice device, string previousStatus, int previousFailures, bool succeeded, DeviceErrorCode code, string message, CancellationToken cancellationToken)
    {
        device.LastErrorCode = code == DeviceErrorCode.None ? null : code.ToString();
        device.LastError = succeeded ? null : Truncate(message, 1000);
        device.Status = succeeded ? "online" : "error";
        if (succeeded)
        {
            device.ConsecutiveFailures = 0;
            device.NextAttemptAt = null;
            db.OutboxEvents.Add(OutboxEventFactory.Create("DeviceStatusChanged", eventId => new { deviceId = device.Id, status = "online", eventId }));
        }
        else
        {
            device.ConsecutiveFailures++;
            device.NextAttemptAt = DateTimeOffset.UtcNow.Add(NextDelay(device.ConsecutiveFailures, device.SyncIntervalSeconds));
            connections.Invalidate(device.Id);
            db.OutboxEvents.Add(OutboxEventFactory.Create("DeviceStatusChanged", eventId => new { deviceId = device.Id, status = "error", eventId }));
            db.OutboxEvents.Add(OutboxEventFactory.Create("DeviceError", eventId => new { deviceId = device.Id, message = Truncate(message, 500), eventId }));
        }
        await db.SaveChangesAsync(cancellationToken);

        await CreateNotificationsAsync(device, previousStatus, previousFailures, succeeded, code, cancellationToken);
        await realtimeNotifier.NotifyHealthUpdatedAsync(
            device.Id, device.Status, device.LastSeenAt, device.LastSyncAt,
            device.ConsecutiveFailures, device.NextAttemptAt, device.LastError,
            0, 0);
    }

    private async Task CreateNotificationsAsync(AppDevice device, string previousStatus, int previousFailures, bool succeeded, DeviceErrorCode code, CancellationToken cancellationToken)
    {
        if (succeeded)
        {
            if (string.Equals(previousStatus, "error", StringComparison.OrdinalIgnoreCase))
            {
                await notifications.CreateAsync(new DeviceNotificationCreate(
                    NotificationCategories.DeviceReconnected, "info", "Device reconnected",
                    $"Device '{device.Name}' reconnected and completed synchronization.",
                    device.Id, device.Name), cancellationToken);
                if (previousFailures >= 3)
                    await notifications.CreateAsync(new DeviceNotificationCreate(
                        NotificationCategories.AttendanceRecoveryGap, "warning", "Possible attendance recovery gap",
                        $"Device '{device.Name}' recovered after {previousFailures} failed connection attempts. Review attendance records for the interruption period.",
                        device.Id, device.Name, DedupWindow: TimeSpan.FromHours(24)), cancellationToken);
            }
            return;
        }
        if (code == DeviceErrorCode.UnsupportedOperation) return;
        if (string.Equals(previousStatus, "online", StringComparison.OrdinalIgnoreCase))
            await notifications.CreateAsync(new DeviceNotificationCreate(
                NotificationCategories.DeviceDisconnected, "warning", "Device disconnected",
                $"Device '{device.Name}' is no longer reachable. Attendance collection is interrupted until it reconnects.",
                device.Id, device.Name), cancellationToken);
        if (code is DeviceErrorCode.InvalidCredentials or DeviceErrorCode.AuthenticationFailed)
            await notifications.CreateAsync(new DeviceNotificationCreate(
                NotificationCategories.AuthenticationFailure, "critical", "Device authentication failed",
                $"Device '{device.Name}' rejected its stored credentials. Update the device credentials; no protocol payload or password is included in this notification.",
                device.Id, device.Name), cancellationToken);
        if (device.ConsecutiveFailures >= 3)
            await notifications.CreateAsync(new DeviceNotificationCreate(
                NotificationCategories.RepeatedConnectionFailure, "critical", "Repeated device connection failures",
                $"Device '{device.Name}' has failed {device.ConsecutiveFailures} consecutive synchronization attempts.",
                device.Id, device.Name, DedupWindow: TimeSpan.FromMinutes(30)), cancellationToken);
        if (code is DeviceErrorCode.NetworkUnreachable or DeviceErrorCode.Timeout)
            await notifications.CreateAsync(new DeviceNotificationCreate(
                NotificationCategories.NetworkConfigurationRequired, "warning", "Network configuration required",
                $"Device '{device.Name}' is unreachable on the network. Verify its address, network adapter and local subnet; no network settings were changed automatically.",
                device.Id, device.Name, DedupWindow: TimeSpan.FromHours(1)), cancellationToken);
        await notifications.CreateAsync(new DeviceNotificationCreate(
            NotificationCategories.SynchronizationFailure, "warning", "Device synchronization failed",
            $"Synchronization failed for device '{device.Name}' ({code}). Check connectivity and device configuration.",
            device.Id, device.Name), cancellationToken);
    }

    private void QueueSyncStarted(AppDevice device)
        => db.OutboxEvents.Add(OutboxEventFactory.Create("DeviceSynchronizationStarted", eventId =>
            new AttendanceSystem.Realtime.Events.DeviceSynchronizationStartedEvent(device.Id, device.Name, DateTimeOffset.UtcNow) { EventId = eventId }));

    private void QueueSyncCompleted(AppDevice device, bool succeeded, int recordsAccepted, int quarantined, string? errorMessage, DateTimeOffset startedAt)
        => db.OutboxEvents.Add(OutboxEventFactory.Create("DeviceSynchronizationCompleted", eventId =>
            new AttendanceSystem.Realtime.Events.DeviceSynchronizationCompletedEvent(device.Id, device.Name, succeeded,
                recordsAccepted, 0, quarantined, 0, errorMessage is null ? null : Truncate(errorMessage, 500),
                DateTimeOffset.UtcNow, eventId, startedAt)));

    private void QueueSyncFailed(AppDevice device, string errorMessage)
        => db.OutboxEvents.Add(OutboxEventFactory.Create("DeviceSynchronizationFailed", eventId =>
            new AttendanceSystem.Realtime.Events.DeviceSynchronizationFailedEvent(device.Id, device.Name, Truncate(errorMessage, 500), DateTimeOffset.UtcNow) { EventId = eventId }));

    private static DateTimeOffset? ParseCursor(string? cursor)
        => DateTimeOffset.TryParse(cursor, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsed) ? parsed : null;

    private static string Truncate(string value, int max) => value.Length <= max ? value : value[..max];
}
