using AttendanceSystem.Application.Settings;
using AttendanceSystem.Infrastructure.Persistence;
using AttendanceSystem.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;

namespace AttendanceSystem.Worker.Workers;

/// <summary>
/// Schedules one synchronization pass per enabled device. Polling interval and backoff are per device, a
/// failing device does not stop subsequent devices, and the same pass is used by the manual API endpoint.
/// </summary>
public sealed class DeviceSyncWorker(
    IServiceScopeFactory scopeFactory,
    ILogger<DeviceSyncWorker> logger) : BackgroundService
{
    private static readonly TimeSpan Tick = TimeSpan.FromSeconds(10);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Tick);
        do
        {
            try { await TickAsync(stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception exception) { logger.LogError(exception, "Unexpected device synchronization cycle failure"); }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    private async Task TickAsync(CancellationToken cancellationToken)
    {
        List<Guid> deviceIds;
        using (var scope = scopeFactory.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            deviceIds = await db.Devices.AsNoTracking()
                .Where(x => x.IsEnabled && x.ScheduledSyncEnabled && x.Status != "disabled")
                .OrderBy(x => x.Name)
                .Select(x => x.Id)
                .ToListAsync(cancellationToken);
        }

        foreach (var deviceId in deviceIds)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!await IsDueAsync(deviceId, cancellationToken)) continue;
            using var scope = scopeFactory.CreateScope();
            var sync = scope.ServiceProvider.GetRequiredService<DeviceSyncService>();
            try
            {
                var result = await sync.SyncAsync(deviceId, cancellationToken, scheduled: true);
                if (!result.Succeeded && result.Code != AttendanceSystem.Application.DTOs.Devices.DeviceErrorCode.DeviceBusy)
                    logger.LogWarning("Device {DeviceId} synchronization failed: {Code}", deviceId, result.Code);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                logger.LogError("Device {DeviceId} synchronization threw unexpectedly ({ExceptionType}); other devices continue", deviceId, exception.GetType().Name);
            }
        }
    }

    private async Task<bool> IsDueAsync(Guid deviceId, CancellationToken cancellationToken)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var settings = scope.ServiceProvider.GetRequiredService<ISystemSettingsService>();
        var device = await db.Devices.AsNoTracking()
            .Where(x => x.Id == deviceId)
            .Select(x => new { x.SyncIntervalSeconds, x.NextAttemptAt, x.LastAttemptAt, x.IsEnabled, x.ScheduledSyncEnabled })
            .SingleOrDefaultAsync(cancellationToken);
        if (device is null || !device.IsEnabled || !device.ScheduledSyncEnabled) return false;

        var now = DateTimeOffset.UtcNow;
        if (device.NextAttemptAt is { } next && next > now) return false;
        var intervalSeconds = device.SyncIntervalSeconds > 0
            ? device.SyncIntervalSeconds
            : (await settings.GetAsync(cancellationToken)).DeviceSyncIntervalSeconds;
        var interval = TimeSpan.FromSeconds(Math.Clamp(intervalSeconds, 1, 3600));
        if (device.LastAttemptAt is { } recorded && now - recorded < interval) return false;
        return true;
    }
}
