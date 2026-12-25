using AttendanceSystem.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace AttendanceSystem.Infrastructure.Services;

/// <summary>Watches durable cancellation requests using an independent scope; never shares the ingestion DbContext.</summary>
public static class DeviceSyncCancellation
{
    public static async Task WatchAsync(IServiceScopeFactory scopes, Guid runId, CancellationTokenSource active, CancellationToken stop, ILogger logger)
    {
        try
        {
            while (!stop.IsCancellationRequested)
            {
                await Task.Delay(TimeSpan.FromSeconds(1), stop);
                try
                {
                    using var scope = scopes.CreateScope();
                    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                    var request = await db.DeviceSyncRuns.AsNoTracking().Where(x => x.Id == runId)
                        .Select(x => new { x.CancelRequestedAt, x.CompletedAt }).SingleOrDefaultAsync(stop);
                    if (request is null || request.CompletedAt != null) return;
                    if (request.CancelRequestedAt != null) { active.Cancel(); return; }
                }
                catch (OperationCanceledException) when (stop.IsCancellationRequested) { return; }
                catch (Exception e) { logger.LogWarning("Cancellation watcher unavailable ({ExceptionType})", e.GetType().Name); }
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
    }
}
