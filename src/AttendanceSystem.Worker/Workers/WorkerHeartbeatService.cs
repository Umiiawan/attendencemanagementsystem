using AttendanceSystem.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AttendanceSystem.Worker.Workers;

/// <summary>Persists a liveness heartbeat so the API can report real worker state instead of guessing.</summary>
public sealed class WorkerHeartbeatService(IServiceScopeFactory scopes, ILogger<WorkerHeartbeatService> logger) : BackgroundService
{
    public const string HeartbeatKey = "WorkerHeartbeatUtc";
    public const string StartedKey = "WorkerStartedUtc";

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await WriteAsync(StartedKey, onlyOnce: true, stoppingToken);
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30));
        do
        {
            try { await WriteAsync(HeartbeatKey, onlyOnce: false, stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception exception) { logger.LogError(exception, "Unable to persist worker heartbeat"); }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    private async Task WriteAsync(string key, bool onlyOnce, CancellationToken cancellationToken)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var now = DateTimeOffset.UtcNow;
        var row = await db.Settings.SingleOrDefaultAsync(x => x.Key == key, cancellationToken);
        if (row is null) db.Settings.Add(new AppSetting { Key = key, Value = now.ToString("O"), UpdatedAt = now });
        else if (onlyOnce) return;
        else { row.Value = now.ToString("O"); row.UpdatedAt = now; }
        await db.SaveChangesAsync(cancellationToken);
    }
}
