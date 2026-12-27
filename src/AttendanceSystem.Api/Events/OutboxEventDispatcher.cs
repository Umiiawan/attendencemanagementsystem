using System.Text.Json;
using AttendanceSystem.Application.DTOs.Attendance;
using AttendanceSystem.Application.DTOs.Events;
using AttendanceSystem.Application.Security;
using AttendanceSystem.Infrastructure.Persistence;
using AttendanceSystem.Realtime.Events;
using AttendanceSystem.Realtime.Hubs;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AttendanceSystem.Api.Events;

public sealed class OutboxEventDispatcher(
    IServiceScopeFactory scopes,
    IHubContext<AttendanceHub, IAttendanceClient> attendance,
    IHubContext<DoorEventsHub, IDoorEventsClient> doors,
    IHubContext<DeviceStatusHub, IDeviceStatusClient> devices,
    IOptions<OutboxOptions> options,
    ILogger<OutboxEventDispatcher> logger) : BackgroundService
{
    private sealed record SnapshotPayload(Guid AttendanceLogId);
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web) { PropertyNameCaseInsensitive = true };
    private DateTimeOffset _lastCleanup = DateTimeOffset.MinValue;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var pollInterval = TimeSpan.FromMilliseconds(Math.Clamp(options.Value.PollIntervalMilliseconds, 100, 60_000));
        using var timer = new PeriodicTimer(pollInterval);
        do
        {
            try { await OutboxBatchDrain.RunAsync(DispatchBatchAsync, stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception exception) { logger.LogError(exception, "Outbox dispatcher cycle failed; pending events will be retried"); }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    private async Task<bool> DispatchBatchAsync(CancellationToken cancellationToken)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var batchSize = Math.Clamp(options.Value.BatchSize, 1, 500);
        var maxRetries = Math.Clamp(options.Value.MaxRetries, 1, 50);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var now = DateTimeOffset.UtcNow;
        var events = await db.OutboxEvents.FromSqlInterpolated($"""
            SELECT * FROM event_outbox
            WHERE status = 'pending' AND next_attempt_at <= {now} AND retry_count < {maxRetries}
            ORDER BY created_at
            LIMIT {batchSize}
            FOR UPDATE SKIP LOCKED
            """).ToListAsync(cancellationToken);
        if (events.Count == 0)
        {
            await transaction.CommitAsync(cancellationToken);
            await CleanupAsync(db, now, cancellationToken);
            return false;
        }

        foreach (var item in events)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                await PublishAsync(item, cancellationToken);
                item.ProcessedAt = DateTimeOffset.UtcNow;
                item.Status = "processed";
                item.LastError = null;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
            catch (Exception exception)
            {
                item.RetryCount++;
                item.LastError = Truncate(exception.Message, 2000);
                item.Status = item.RetryCount >= maxRetries ? "dead_letter" : "pending";
                var delaySeconds = Math.Min(3600, Math.Pow(2, Math.Min(item.RetryCount, 11)));
                item.NextAttemptAt = DateTimeOffset.UtcNow.AddSeconds(delaySeconds);
                logger.LogWarning(exception, "Outbox event {EventId} of type {EventType} failed; retry {RetryCount}/{MaxRetries}", item.Id, item.EventType, item.RetryCount, maxRetries);
            }
        }
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        await CleanupAsync(db, DateTimeOffset.UtcNow, cancellationToken);
        return events.Count == batchSize;
    }

    private async Task PublishAsync(AppOutboxEvent item, CancellationToken ct)
    {
        switch (item.EventType)
        {
            case "AttendancePunchReceived":
            {
                var payload = Deserialize<AttendanceLogDto>(item.Payload) with { EventId = item.Id };
                await attendance.Clients.Group(AppPermissions.GroupName(AppPermissions.AttendanceRawView)).PunchReceived(payload);
                await attendance.Clients.Group(AppPermissions.GroupName(AppPermissions.LiveView)).PunchReceived(payload);
                break;
            }
            case "AttendanceSnapshotAvailable":
            {
                var payload = Deserialize<SnapshotPayload>(item.Payload);
                await attendance.Clients.Group(AppPermissions.GroupName(AppPermissions.AttendanceSnapshotsView)).SnapshotAvailable(payload.AttendanceLogId, item.Id);
                break;
            }
            case "AttendanceSummaryUpdated":
            {
                var payload = Deserialize<SummaryPayload>(item.Payload);
                await attendance.Clients.Group(AppPermissions.GroupName(AppPermissions.AttendanceDailyView)).SummaryUpdated(payload.EmployeeId, payload.Date, item.Id);
                await attendance.Clients.Group(AppPermissions.GroupName(AppPermissions.AttendanceMonthlyView)).SummaryUpdated(payload.EmployeeId, payload.Date, item.Id);
                break;
            }
            case "DoorEventReceived":
            {
                var payload = Deserialize<DoorEventDto>(item.Payload) with { EventId = item.Id };
                await doors.Clients.Group(AppPermissions.GroupName(AppPermissions.LiveView)).DoorEventReceived(payload);
                break;
            }
            case "AlarmRaised":
            {
                var payload = Deserialize<AlarmDto>(item.Payload) with { EventId = item.Id };
                await doors.Clients.Group(AppPermissions.GroupName(AppPermissions.LiveView)).AlarmRaised(payload);
                break;
            }
            case "DoorStatusChanged":
            {
                var payload = Deserialize<DoorStatusPayload>(item.Payload);
                await doors.Clients.Group(AppPermissions.GroupName(AppPermissions.LiveView)).DoorStatusChanged(payload.DoorId, payload.Status, item.Id);
                break;
            }
            case "DeviceStatusChanged":
            {
                var payload = Deserialize<DeviceStatusPayload>(item.Payload);
                foreach (var group in DeviceEventGroups())
                    await devices.Clients.Group(group).DeviceStatusChanged(payload.DeviceId, payload.Status, item.Id);
                break;
            }
            case "DeviceSynchronizationStarted":
            {
                var payload = Deserialize<DeviceSynchronizationStartedEvent>(item.Payload) with { EventId = item.Id };
                foreach (var group in DeviceEventGroups())
                    await devices.Clients.Group(group).DeviceSynchronizationStarted(payload);
                break;
            }
            case "DeviceSynchronizationCompleted":
            {
                var payload = Deserialize<DeviceSynchronizationCompletedEvent>(item.Payload) with { EventId = item.Id };
                foreach (var group in DeviceEventGroups())
                    await devices.Clients.Group(group).DeviceSynchronizationCompleted(payload);
                break;
            }
            case "DeviceSynchronizationFailed":
            {
                var payload = Deserialize<DeviceSynchronizationFailedEvent>(item.Payload) with { EventId = item.Id };
                foreach (var group in DeviceEventGroups())
                    await devices.Clients.Group(group).DeviceSynchronizationFailed(payload);
                break;
            }
            case "DeviceNotificationCreated":
            {
                var payload = Deserialize<DeviceNotificationCreatedEvent>(item.Payload) with { EventId = item.Id };
                if (payload.DeviceId != Guid.Empty)
                    await devices.Clients.Group($"device:{payload.DeviceId}").DeviceNotificationCreated(payload);
                await devices.Clients.Group("notifications").DeviceNotificationCreated(payload);
                break;
            }
            case "DeviceError":
            {
                var payload = Deserialize<DeviceErrorPayload>(item.Payload);
                await devices.Clients.Group(AppPermissions.GroupName(AppPermissions.DevicesView)).DeviceError(payload.DeviceId, payload.Message, item.Id);
                await devices.Clients.Group(AppPermissions.GroupName(AppPermissions.DevicesSync)).DeviceError(payload.DeviceId, payload.Message, item.Id);
                break;
            }
            case "LicenseStatusChanged":
            {
                var payload = Deserialize<LicenseStatusPayload>(item.Payload);
                await devices.Clients.Group("admin").LicenseStatusChanged(payload.Status, payload.DaysRemaining, item.Id);
                break;
            }
            default:
                throw new InvalidOperationException($"Unknown outbox event type '{item.EventType}'.");
        }
    }

    private async Task CleanupAsync(AppDbContext db, DateTimeOffset now, CancellationToken ct)
    {
        if (now - _lastCleanup < TimeSpan.FromHours(24)) return;
        var cutoff = now.AddDays(-Math.Clamp(options.Value.RetentionDays, 1, 3650));
        var deleted = await db.OutboxEvents.Where(x => x.Status == "processed" && x.ProcessedAt < cutoff).ExecuteDeleteAsync(ct);
        if (deleted > 0) logger.LogInformation("Removed {OutboxEventCount} processed outbox events older than {Cutoff}", deleted, cutoff);
        _lastCleanup = now;
    }

    private static IEnumerable<string> DeviceEventGroups()
        => [AppPermissions.GroupName(AppPermissions.DevicesView), AppPermissions.GroupName(AppPermissions.DevicesSync),
            AppPermissions.GroupName(AppPermissions.DevicesDiscovery), AppPermissions.GroupName(AppPermissions.LiveView)];

    private static T Deserialize<T>(string payload) where T : class
        => JsonSerializer.Deserialize<T>(payload, JsonOptions) ?? throw new InvalidDataException("Outbox payload is empty or invalid.");
    private static string Truncate(string text, int max) => text.Length <= max ? text : text[..max];
    private sealed record SummaryPayload(Guid EmployeeId, DateOnly Date, Guid? EventId);
    private sealed record DoorStatusPayload(Guid DoorId, string Status, Guid? EventId);
    private sealed record DeviceStatusPayload(Guid DeviceId, string Status, Guid? EventId);
    private sealed record DeviceErrorPayload(Guid DeviceId, string Message, Guid? EventId);
    private sealed record LicenseStatusPayload(string Status, int DaysRemaining, Guid? EventId);
}
