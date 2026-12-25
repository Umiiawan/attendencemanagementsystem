using AttendanceSystem.Application.DTOs.Images;

namespace AttendanceSystem.Worker.Workers;

public sealed class SnapshotRetentionWorker(
    IServiceScopeFactory scopeFactory,
    ILogger<SnapshotRetentionWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30));
        var nextCleanup = DateTimeOffset.MinValue;
        do
        {
            try
            {
                using var scope = scopeFactory.CreateScope();
                var snapshots = scope.ServiceProvider.GetRequiredService<IAttendanceSnapshotService>();
                await snapshots.RetrievePendingAsync(stoppingToken);
                if (DateTimeOffset.UtcNow >= nextCleanup) { await snapshots.CleanupExpiredAsync(stoppingToken); nextCleanup = DateTimeOffset.UtcNow.AddHours(1); }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception exception) { logger.LogError("Snapshot worker failed: {FailureType}", exception.GetType().Name); }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
