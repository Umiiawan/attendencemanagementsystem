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
using Microsoft.Extensions.DependencyInjection;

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
    ILogger<DeviceSyncService> logger, IServiceScopeFactory? scopes = null)
{
    public async Task<DeviceSyncResultDto> SyncAsync(Guid deviceId, CancellationToken cancellationToken, bool scheduled = false)
    {
        await using var operation = await DeviceFleetOperation.TryAcquireAsync(db, deviceId, cancellationToken, synchronization: true);
        if (operation is null) return new(deviceId, false, DeviceErrorCode.DeviceBusy, "Another device operation is running.", 0, 0, 0, 0, DateTimeOffset.UtcNow);
        var device = await db.Devices.SingleOrDefaultAsync(x => x.Id == deviceId, cancellationToken);
        if (device is null || !device.IsEnabled || (scheduled && !device.ScheduledSyncEnabled))
            return new(deviceId, false, DeviceErrorCode.UnsupportedOperation, "Device or schedule is disabled or missing.", 0, 0, 0, 0, DateTimeOffset.UtcNow);
        if (scheduled && (device.NextAttemptAt > DateTimeOffset.UtcNow || device.LastAttemptAt?.AddSeconds(device.SyncIntervalSeconds) > DateTimeOffset.UtcNow))
            return new(deviceId, false, DeviceErrorCode.DeviceBusy, "Synchronization is not due.", 0, 0, 0, 0, DateTimeOffset.UtcNow);
        var enforcement = await license.GetAsync(cancellationToken);
        if (!enforcement.AllowPassiveIngestion)
            return new(deviceId, false, DeviceErrorCode.Rejected, "License policy blocks synchronization.", 0, 0, 0, 0, DateTimeOffset.UtcNow);
        var interrupted = await db.DeviceSyncRuns.Where(x => x.DeviceId == deviceId && x.CompletedAt == null && x.Stage != "interrupted").ToListAsync(cancellationToken);
        foreach (var old in interrupted) { old.Stage = "interrupted"; old.Code = "Interrupted"; }
        // Interrupted records have no invented completion time.
        var run = new AppDeviceSyncRun { Id = Guid.NewGuid(), DeviceId = deviceId, StartedAt = DateTimeOffset.UtcNow };
        db.DeviceSyncRuns.Add(run);
        device.LastAttemptAt = run.StartedAt;
        QueueSyncStarted(device);
        await db.SaveChangesAsync(cancellationToken);
        using var active = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        using var stopWatcher = new CancellationTokenSource();
        var watcher = scopes is null ? Task.CompletedTask : DeviceSyncCancellation.WatchAsync(scopes, run.Id, active, stopWatcher.Token, logger);
        try
        {
            var result = await SyncCoreAsync(device, run, active.Token);
            active.Token.ThrowIfCancellationRequested();
            run.Stage = result.Succeeded ? "completed" : "failed";
            run.Code = result.Code.ToString();
            run.CompletedAt = result.CompletedAt;
            run.AttendanceStored = result.PunchesStored;
            run.AccessStored = result.DoorEventsStored;
            await db.SaveChangesAsync(active.Token);
            return result;
        }
        catch (OperationCanceledException) when (active.IsCancellationRequested)
        {
            connections.Invalidate(deviceId);
            db.ChangeTracker.Clear();
            run = await db.DeviceSyncRuns.SingleAsync(x => x.Id == run.Id, CancellationToken.None);
            if (run.CompletedAt is null)
            {
                run.Stage = cancellationToken.IsCancellationRequested ? "interrupted" : "canceled";
                run.Code = "Canceled"; run.CompletedAt = DateTimeOffset.UtcNow;
                QueueSyncCompleted(device, false, 0, 0, "Synchronization canceled; any already stored records are retained.", run.StartedAt);
                await db.SaveChangesAsync(CancellationToken.None);
            }
            if (cancellationToken.IsCancellationRequested) throw;
            // A request can arrive after the final commit: report the actual committed outcome.
            var code = Enum.TryParse<DeviceErrorCode>(run.Code, out var parsed) ? parsed : DeviceErrorCode.Canceled;
            return new(deviceId, run.Stage == "completed", code,
                run.Stage == "completed" ? "Synchronization completed before cancellation." : "Synchronization ended. Stored records are retained.",
                run.AttendanceStored ?? 0, run.AccessStored ?? 0, 0, 0, run.CompletedAt.Value);
        }
        finally
        {
            stopWatcher.Cancel();
            await watcher;
        }
    }

    private async Task<DeviceSyncResultDto> SyncCoreAsync(AppDevice device, AppDeviceSyncRun run, CancellationToken cancellationToken)
    {
        var deviceId = device.Id;
        var previousStatus = device.Status;
        var previousFailures = device.ConsecutiveFailures;
        var attemptStartedAt = run.StartedAt;
        var configuration = await settings.GetAsync(cancellationToken);
        ConnectedDevice? connected;
        string connectMessage;
        try
        {
            var connection = credentials.Connection(device);
            (connected, connectMessage) = await connections.GetOrConnectAsync(device.Id, device.Brand, connection, cancellationToken);
        }
        catch (DeviceConnectionFailure failure)
        {
            var failureCode = failure.Code == DeviceErrorCode.None ? DeviceErrorCode.NetworkUnreachable : failure.Code;
            var safe = FleetHealth.Recovery(failureCode, device.Brand);
            CompleteFailedRun(run, failureCode);
            QueueSyncFailed(device, safe);
            QueueSyncCompleted(device, false, 0, 0, safe, attemptStartedAt);
            await SaveAttemptAsync(device, previousStatus, previousFailures, false, failureCode, safe, cancellationToken);
            return new(deviceId, false, failureCode, safe, 0, 0, 0, 0, DateTimeOffset.UtcNow);
        }
        catch (NotSupportedException)
        {
            const string safe = "No supported adapter is available for this device.";
            CompleteFailedRun(run, DeviceErrorCode.UnsupportedOperation);
            QueueSyncCompleted(device, false, 0, 0, safe, attemptStartedAt);
            await SaveAttemptAsync(device, previousStatus, previousFailures, false, DeviceErrorCode.UnsupportedOperation, safe, cancellationToken);
            return new(deviceId, false, DeviceErrorCode.UnsupportedOperation, safe, 0, 0, 0, 0, DateTimeOffset.UtcNow);
        }
        catch (InvalidOperationException)
        {
            logger.LogWarning("Device {DeviceId} authentication failed", device.Id);
            const string safeMessage = "Device authentication failed. Verify the stored credentials.";
            CompleteFailedRun(run, DeviceErrorCode.InvalidCredentials);
            QueueSyncFailed(device, safeMessage);
            QueueSyncCompleted(device, false, 0, 0, safeMessage, attemptStartedAt);
            await SaveAttemptAsync(device, previousStatus, previousFailures, false, DeviceErrorCode.InvalidCredentials, safeMessage, cancellationToken);
            return new(deviceId, false, DeviceErrorCode.InvalidCredentials, safeMessage, 0, 0, 0, 0, DateTimeOffset.UtcNow);
        }

        if (connected is null)
        {
            const string safeMessage = "Device is unreachable on the current network. Check the device address and network configuration.";
            CompleteFailedRun(run, DeviceErrorCode.NetworkUnreachable);
            QueueSyncFailed(device, safeMessage);
            QueueSyncCompleted(device, false, 0, 0, safeMessage, attemptStartedAt);
            await SaveAttemptAsync(device, previousStatus, previousFailures, false, DeviceErrorCode.NetworkUnreachable, safeMessage, cancellationToken);
            return new(deviceId, false, DeviceErrorCode.NetworkUnreachable, safeMessage, 0, 0, 0, 0, DateTimeOffset.UtcNow);
        }

        if (connected.ProbeLatencyMs is { } latency)
        {
            device.ConnectionLatencyMs = latency;
            device.LastConnectedAt = DateTime.UtcNow;
        }

        // ZKTeco returns the entire bounded attendance table, not an incremental server-side window.
        // Replay it using durable event identities; wall-clock cutoffs can lose late or clock-corrected punches.
        var since = AttendanceReadSince(connected.Driver.Brand, device.SyncCursor, device.LastSyncAt,
            DateTimeOffset.UtcNow, configuration.InitialPunchLookbackHours);

        var punches = 0;
        var quarantined = 0;
        var duplicates = 0;
        var pendingQuarantine = 0;
        var recoveredQuarantine = 0;
        var unresolvedReasons = new Dictionary<string, int>();
        DeviceErrorCode code = DeviceErrorCode.None;
        var message = "Synchronization completed.";

        try
        {
            run.Stage = "retrieving";
            await db.SaveChangesAsync(cancellationToken);

            // Pull only advertised streams. A read-only access controller is not an attendance terminal.
            var capabilities = connected.Driver.Capabilities;
            device.Capabilities = capabilities.ToString();
            var supportsPunches = capabilities.HasFlag(DeviceCapability.AttendanceEvents);
            var supportsAccess = capabilities.HasFlag(DeviceCapability.DoorEvents);
            DateTimeOffset? latest = null;
            if (supportsPunches)
            {
                var pulled = await connected.Driver.PullPunchesAsync(connected.Connection, since, cancellationToken);
                if (pulled.Succeeded)
                {
                    var records = pulled.Punches.Select(x => new Application.DTOs.Attendance.PunchRecord(x.EmployeeCode, x.PunchTime,
                        x.VerificationType, x.Direction, x.DoorId, x.RawPayload, x.VendorEventId)).ToArray();
                    if (connected.Driver.Brand == "zkteco")
                    {
                        foreach (var batch in records.Chunk(500))
                        {
                            var result = await processor.StoreAndProcessDetailedAsync(device.Id, batch, cancellationToken);
                            punches += result.Imported;
                            duplicates += result.Duplicates;
                            quarantined += result.NewQuarantine;
                            pendingQuarantine += result.PendingQuarantine;
                            recoveredQuarantine += result.RecoveredQuarantine;
                            foreach (var reason in result.UnresolvedReasons)
                                unresolvedReasons[reason.Key] = unresolvedReasons.GetValueOrDefault(reason.Key) + reason.Value;
                        }
                    }
                    else
                    {
                        var before = await db.UnmatchedDeviceEvents.CountAsync(x => x.DeviceId == device.Id, cancellationToken);
                        if (connected.Driver.Brand == "anviz-local")
                            punches = await processor.StoreAndProcessAsync(device.Id, records, cancellationToken);
                        else
                            foreach (var record in records)
                                punches += await processor.StoreAndProcessAsync(device.Id, [record], cancellationToken);
                        quarantined = Math.Max(0, await db.UnmatchedDeviceEvents.CountAsync(x => x.DeviceId == device.Id, cancellationToken) - before);
                        duplicates = Math.Max(0, records.Length - punches - quarantined);
                    }
                    logger.LogInformation("Device {DeviceId} attendance ingestion: {Received} records, {Duplicates} duplicates, {Unmatched} newly quarantined, {Pending} still quarantined, {Recovered} quarantine rows recovered, {Imported} imported; unresolved reasons {Reasons}",
                        device.Id, records.Length, duplicates, quarantined, pendingQuarantine, recoveredQuarantine, punches,
                        string.Join(", ", unresolvedReasons.Select(x => $"{x.Key}={x.Value}")));
                    if (connected.Driver.Brand == "hikvision")
                        await EventSnapshotQueue.EnqueueAsync(db, device, connected.Connection, pulled.Punches, cancellationToken);
                    if (pulled.Punches.Count > 0) latest = pulled.Punches.Max(x => x.PunchTime);
                }
                else { code = pulled.Code == DeviceErrorCode.None ? DeviceErrorCode.InvalidResponse : pulled.Code; message = pulled.Message; }
            }

            var doorStored = 0;
            if (supportsAccess)
            {
                run.Stage = "access-events";
                await db.SaveChangesAsync(cancellationToken);
                var accessEvents = await connected.Driver.PullAccessEventsAsync(connected.Connection, since, cancellationToken);
                if (accessEvents.Succeeded)
                {
                    var ingestion = await doorEvents.StoreAsync(device.Id, accessEvents.Events, cancellationToken);
                    doorStored = ingestion.Stored;
                    if (!supportsPunches && accessEvents.NextCursor is { } cursor && cursor >= since)
                        latest = cursor;
                    else if (!supportsPunches && accessEvents.Events.Count > 0)
                    {
                        var lastAccess = accessEvents.Events.Max(x => x.EventTime);
                        if (latest is null || lastAccess > latest) latest = lastAccess;
                    }
                }
                else if (code == DeviceErrorCode.None)
                { code = accessEvents.Code == DeviceErrorCode.None ? DeviceErrorCode.InvalidResponse : accessEvents.Code; message = accessEvents.Message; }
            }
            if (!supportsPunches && !supportsAccess)
            { code = DeviceErrorCode.UnsupportedOperation; message = "Adapter does not expose an implemented event stream."; }
            cancellationToken.ThrowIfCancellationRequested();
            // Never move the shared durable cursor when any supported stream failed. Replays are idempotent.
            if (CanAdvanceAttendanceCursor(code, device.SyncCursor, latest))
                device.SyncCursor = latest!.Value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);

            var succeeded = code == DeviceErrorCode.None;
            if (succeeded || code is not (DeviceErrorCode.NetworkUnreachable or DeviceErrorCode.Timeout or DeviceErrorCode.AuthenticationFailed or DeviceErrorCode.InvalidCredentials))
            {
                device.LastSeenAt = DateTime.UtcNow;
                device.LastConnectedAt = DateTime.UtcNow;
            }
            if (succeeded)
            {
                device.LastSyncAt = DateTimeOffset.UtcNow;
                if (supportsPunches) device.LastAttendanceSyncAt = device.LastSyncAt;
            }
            if (!succeeded) message = FleetHealth.Recovery(code, device.Brand);
            run.Stage = succeeded ? "completed" : "failed";
            run.Code = code.ToString();
            run.CompletedAt = DateTimeOffset.UtcNow;
            run.AttendanceStored = punches;
            run.AccessStored = doorStored;
            QueueSyncCompleted(device, succeeded, punches, quarantined, succeeded ? null : message, attemptStartedAt);
            if (!succeeded) QueueSyncFailed(device, message);
            await SaveAttemptAsync(device, previousStatus, previousFailures, succeeded, code, message, cancellationToken);

            if (succeeded)
                logger.LogInformation("Device {DeviceId} synchronized: {Punches} punches, {DoorEvents} access events", device.Id, punches, doorStored);
            else
                logger.LogWarning("Device {DeviceId} synchronized with errors: {Code} {Message}", device.Id, code, message);

            return new(deviceId, succeeded, code, message, punches, doorStored, quarantined, 0, DateTimeOffset.UtcNow)
            { AttendanceDuplicates = duplicates, PendingQuarantine = pendingQuarantine, RecoveredQuarantine = recoveredQuarantine };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            connections.Invalidate(device.Id);
            logger.LogWarning("Device {DeviceId} synchronization failed ({ExceptionType})", device.Id, exception.GetType().Name);
            QueueSyncFailed(device, "Device synchronization failed.");
            QueueSyncCompleted(device, false, punches, quarantined, "Device synchronization failed.", attemptStartedAt);
            await SaveAttemptAsync(device, previousStatus, previousFailures, false, DeviceErrorCode.InvalidResponse, "Device synchronization failed.", cancellationToken);
            return new(deviceId, false, DeviceErrorCode.InvalidResponse, "Device synchronization failed.", punches, 0, 0, 0, DateTimeOffset.UtcNow);
        }
    }

    private static void CompleteFailedRun(AppDeviceSyncRun run, DeviceErrorCode code)
    {
        run.Stage = "failed"; run.Code = code.ToString(); run.CompletedAt = DateTimeOffset.UtcNow;
        run.AttendanceStored = 0; run.AccessStored = 0;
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

        try
        {
            await CreateNotificationsAsync(device, previousStatus, previousFailures, succeeded, code, cancellationToken);
            await realtimeNotifier.NotifyHealthUpdatedAsync(device.Id, device.Status, device.LastSeenAt, device.LastSyncAt,
                device.ConsecutiveFailures, device.NextAttemptAt, device.LastError, 0, 0);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogWarning("Device {DeviceId} operational notification delivery failed ({ExceptionType})", device.Id, e.GetType().Name);
        }
    }

    private async Task CreateNotificationsAsync(AppDevice device, string previousStatus, int previousFailures, bool succeeded, DeviceErrorCode code, CancellationToken cancellationToken)
    {
        if (succeeded)
        {
            var open = await db.DeviceNotifications.Where(x => x.DeviceId == device.Id && x.ResolvedAt == null &&
                DeviceNotificationService.OperationalFailureCategories.Contains(x.Category)).ToListAsync(cancellationToken);
            foreach (var item in open) item.ResolvedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(cancellationToken);
            if (string.Equals(previousStatus, "error", StringComparison.OrdinalIgnoreCase) || open.Count > 0)
            {
                await notifications.CreateAsync(new DeviceNotificationCreate(
                    NotificationCategories.DeviceReconnected, "info", "Device reconnected",
                    $"Device '{device.Name}' reconnected and completed synchronization.",
                    device.Id, device.Name), cancellationToken);
                if (previousFailures >= 3 && device.Capabilities?.Contains(nameof(DeviceCapability.AttendanceEvents), StringComparison.Ordinal) == true)
                    await notifications.CreateAsync(new DeviceNotificationCreate(
                        NotificationCategories.AttendanceRecoveryGap, "warning", "Possible attendance recovery gap",
                        $"Device '{device.Name}' recovered after {previousFailures} failed connection attempts. Review attendance records for the interruption period.",
                        device.Id, device.Name, DedupWindow: TimeSpan.FromHours(24)), cancellationToken);
            }
            return;
        }
        if (code == DeviceErrorCode.UnsupportedOperation) return;
        if ((code is DeviceErrorCode.NetworkUnreachable or DeviceErrorCode.Timeout) && (previousStatus == "online" || previousFailures == 0))
            await notifications.CreateAsync(new DeviceNotificationCreate(
                NotificationCategories.DeviceDisconnected, "warning", "Device disconnected",
                $"Device '{device.Name}' is no longer reachable. Event collection is interrupted until it reconnects.",
                device.Id, device.Name), cancellationToken);
        if (code is DeviceErrorCode.InvalidCredentials or DeviceErrorCode.AuthenticationFailed or DeviceErrorCode.Forbidden)
            await notifications.CreateAsync(new DeviceNotificationCreate(
                NotificationCategories.AuthenticationFailure, "critical", "Device authentication or permission failure",
                FleetHealth.Recovery(code, device.Brand),
                device.Id, device.Name), cancellationToken);
        if (device.ConsecutiveFailures >= 3)
            await notifications.CreateAsync(new DeviceNotificationCreate(
                NotificationCategories.RepeatedConnectionFailure, "critical", "Repeated device connection failures",
                $"Device '{device.Name}' has failed {device.ConsecutiveFailures} consecutive synchronization attempts.",
                device.Id, device.Name, DedupWindow: TimeSpan.FromMinutes(30)), cancellationToken);
        if (FleetHealth.IsMiddleware(device.Brand) && (code is DeviceErrorCode.NetworkUnreachable or DeviceErrorCode.Timeout))
            await notifications.CreateAsync(new DeviceNotificationCreate(
                NotificationCategories.MiddlewareUnavailable, "critical", "Local middleware unreachable",
                $"Check the local middleware service, network and trusted TLS for '{device.Name}'.",
                device.Id, device.Name), cancellationToken);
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

    public static DateTimeOffset AttendanceReadSince(string brand, string? cursor, DateTimeOffset? lastSync,
        DateTimeOffset now, int lookbackHours) => brand == "zkteco" ? DateTimeOffset.MinValue :
        ParseCursor(cursor) ?? lastSync ?? now.AddHours(-Math.Clamp(lookbackHours, 1, 720));

    public static bool CanAdvanceAttendanceCursor(DeviceErrorCode code, string? cursor, DateTimeOffset? latest) =>
        code == DeviceErrorCode.None && latest is not null && (ParseCursor(cursor) is not { } prior || latest >= prior);

    private static DateTimeOffset? ParseCursor(string? cursor)
        => DateTimeOffset.TryParse(cursor, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsed) ? parsed : null;

    private static string Truncate(string value, int max) => value.Length <= max ? value : value[..max];
}
