using System.Globalization;
using AttendanceSystem.Application.DTOs.Devices;
using AttendanceSystem.Application.Licensing;
using AttendanceSystem.Application.Services;
using AttendanceSystem.Application.Settings;
using AttendanceSystem.DAL;
using AttendanceSystem.Infrastructure.Persistence;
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
    ILogger<DeviceSyncService> logger)
{
    public async Task<DeviceSyncResultDto> SyncAsync(Guid deviceId, CancellationToken cancellationToken)
    {
        var device = await db.Devices.SingleOrDefaultAsync(x => x.Id == deviceId, cancellationToken);
        if (device is null)
            return new(deviceId, false, DeviceErrorCode.InvalidResponse, "Device was not found.", 0, 0, 0, 0, DateTimeOffset.UtcNow);

        device.LastAttemptAt = DateTimeOffset.UtcNow;
        if (!device.IsEnabled)
        {
            await SaveAttemptAsync(device, false, DeviceErrorCode.UnsupportedOperation, "Device is disabled.", cancellationToken);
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
            await SaveAttemptAsync(device, false, DeviceErrorCode.InvalidCredentials, exception.Message, cancellationToken);
            return new(deviceId, false, DeviceErrorCode.InvalidCredentials, exception.Message, 0, 0, 0, 0, DateTimeOffset.UtcNow);
        }

        if (connected is null)
        {
            await SaveAttemptAsync(device, false, DeviceErrorCode.NetworkUnreachable, connectMessage, cancellationToken);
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
            var pulled = await connected.Driver.PullPunchesAsync(connected.Connection, since, cancellationToken);
            if (pulled.Succeeded)
            {
                var records = pulled.Punches
                    .Select(x => new Application.DTOs.Attendance.PunchRecord(x.EmployeeCode, x.PunchTime, x.VerificationType,
                        x.Direction, x.DoorId, x.RawPayload, x.VendorEventId))
                    .ToArray();
                punches = await processor.StoreAndProcessAsync(device.Id, records, cancellationToken);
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
            await SaveAttemptAsync(device, succeeded, code, message, cancellationToken);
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
            await SaveAttemptAsync(device, false, DeviceErrorCode.NetworkUnreachable, "Device synchronization failed.", cancellationToken);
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

    private async Task SaveAttemptAsync(AppDevice device, bool succeeded, DeviceErrorCode code, string message, CancellationToken cancellationToken)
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
    }

    private static DateTimeOffset? ParseCursor(string? cursor)
        => DateTimeOffset.TryParse(cursor, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsed) ? parsed : null;

    private static string Truncate(string value, int max) => value.Length <= max ? value : value[..max];
}
