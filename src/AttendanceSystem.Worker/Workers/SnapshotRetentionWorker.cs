using AttendanceSystem.Application.DTOs.Images;

namespace AttendanceSystem.Worker.Workers;

public sealed class SnapshotRetentionWorker(
    IServiceScopeFactory scopeFactory,
    ILogger<SnapshotRetentionWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromHours(1));
        do
        {
            try
            {
                using var scope = scopeFactory.CreateScope();
                var snapshots = scope.ServiceProvider.GetRequiredService<IAttendanceSnapshotService>();
                await snapshots.CleanupExpiredAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception exception) { logger.LogError(exception, "Snapshot retention cleanup failed"); }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
