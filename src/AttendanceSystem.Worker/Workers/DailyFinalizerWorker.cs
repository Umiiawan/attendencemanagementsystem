using AttendanceSystem.Application.Services;
using AttendanceSystem.Application.Settings;
using AttendanceSystem.Infrastructure.Persistence;
using AttendanceSystem.Infrastructure.Time;
using Cronos;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AttendanceSystem.Worker.Workers;

/// <summary>
/// Finalizes completed local attendance dates. A date is only finalized once its latest possible shift
/// end has passed, so overnight shifts are never cut short. Runs immediately at startup (catch-up after
/// downtime) and then on the configured cron in the installation time zone.
/// </summary>
public sealed class DailyFinalizerWorker(
    IServiceScopeFactory scopes,
    IOptions<WorkerOptions> options,
    ILogger<DailyFinalizerWorker> logger) : BackgroundService
{
    internal const string LastFinalizedKey = "LastFinalizedAttendanceDate";

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Catch-up first: a restart after downtime must not leave completed days unresolved.
        await RunOnceAsync(stoppingToken);

        while (!stoppingToken.IsCancellationRequested)
        {
            CronExpression schedule;
            string expression;
            try
            {
                (expression, schedule) = await ResolveScheduleAsync(stoppingToken);
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Unable to read the attendance finalization schedule; retrying in 5 minutes");
                await DelaySafe(TimeSpan.FromMinutes(5), stoppingToken);
                continue;
            }

            var zone = await ResolveZoneAsync(stoppingToken);
            var next = schedule.GetNextOccurrence(DateTimeOffset.UtcNow, zone);
            if (next is null)
            {
                await DelaySafe(TimeSpan.FromMinutes(5), stoppingToken);
                continue;
            }

            if (!await DelaySafe(next.Value - DateTimeOffset.UtcNow, stoppingToken)) break;
            logger.LogInformation("Running scheduled attendance finalization for cron {Cron}", expression);
            await RunOnceAsync(stoppingToken);
        }
    }

    internal async Task RunOnceAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var scope = scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var processor = scope.ServiceProvider.GetRequiredService<IPunchProcessor>();
            var settings = scope.ServiceProvider.GetRequiredService<ISystemSettingsService>();
            var zone = TimeZoneResolver.Resolve(await settings.GetTimeZoneIdAsync(cancellationToken));
            var configuration = await settings.GetAsync(cancellationToken);

            var today = TimeZoneResolver.ToLocalDate(zone, DateTimeOffset.UtcNow);
            var yesterday = today.AddDays(-1);
            var catchUpDays = Math.Clamp(configuration.FinalizationCatchUpDays, 1, 31);
            var earliest = yesterday.AddDays(-(catchUpDays - 1));

            var state = await db.Settings.SingleOrDefaultAsync(x => x.Key == LastFinalizedKey, cancellationToken);
            DateOnly start;
            if (state is not null && DateOnly.TryParse(state.Value, out var lastFinalized))
                start = lastFinalized.AddDays(1);
            else
                start = earliest;
            if (start < earliest) start = earliest;
            if (start > yesterday)
            {
                logger.LogDebug("Attendance finalization is up to date through {Date}", yesterday);
                return;
            }

            var shifts = await db.Shifts.AsNoTracking().Select(x => new { x.StartTime, x.EndTime }).ToListAsync(cancellationToken);
            var maxSpan = shifts.Count == 0 ? TimeSpan.Zero : shifts.Max(x => Span(x.StartTime, x.EndTime));

            DateOnly? finalizedThrough = null;
            for (var date = start; date <= yesterday; date = date.AddDays(1))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var eligibleAt = TimeZoneResolver.LocalToUtc(zone, date.AddDays(1), TimeOnly.MinValue) + maxSpan + TimeSpan.FromHours(3);
                if (DateTimeOffset.UtcNow < eligibleAt) break;

                var processed = await processor.ProcessRangeAsync(date, date, null, cancellationToken);
                logger.LogInformation("Finalized attendance for {Date}; {Count} summaries processed", date, processed);
                finalizedThrough = date;
            }

            if (finalizedThrough is null) return;
            var runKey = "WorkerLastRunUtc";
            var runRow = await db.Settings.SingleOrDefaultAsync(x => x.Key == runKey, cancellationToken);
            if (runRow is null) db.Settings.Add(new AppSetting { Key = runKey, Value = DateTimeOffset.UtcNow.ToString("O"), UpdatedAt = DateTimeOffset.UtcNow });
            else { runRow.Value = DateTimeOffset.UtcNow.ToString("O"); runRow.UpdatedAt = DateTimeOffset.UtcNow; }
            if (state is null)
                db.Settings.Add(new AppSetting { Key = LastFinalizedKey, Value = finalizedThrough.Value.ToString("yyyy-MM-dd"), UpdatedAt = DateTimeOffset.UtcNow });
            else
            {
                state.Value = finalizedThrough.Value.ToString("yyyy-MM-dd");
                state.UpdatedAt = DateTimeOffset.UtcNow;
            }
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Daily attendance finalization failed; the next cycle will retry the same dates");
        }
    }

    private static TimeSpan Span(TimeOnly start, TimeOnly end)
    {
        var duration = end.ToTimeSpan() - start.ToTimeSpan();
        if (duration <= TimeSpan.Zero) duration += TimeSpan.FromHours(24);
        return duration;
    }

    private async Task<(string Expression, CronExpression Schedule)> ResolveScheduleAsync(CancellationToken cancellationToken)
    {
        string expression;
        try
        {
            using var scope = scopes.CreateScope();
            var settings = scope.ServiceProvider.GetRequiredService<ISystemSettingsService>();
            expression = (await settings.GetAsync(cancellationToken)).DailyFinalizationCron;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            expression = options.Value.DailyFinalizationCron;
            logger.LogWarning(exception, "Falling back to the configured worker finalization cron");
        }
        return (expression, CronExpression.Parse(expression, CronFormat.Standard));
    }

    private async Task<TimeZoneInfo> ResolveZoneAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var scope = scopes.CreateScope();
            var settings = scope.ServiceProvider.GetRequiredService<ISystemSettingsService>();
            return TimeZoneResolver.Resolve(await settings.GetTimeZoneIdAsync(cancellationToken));
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogWarning(exception, "Falling back to the configured worker time zone");
            return TimeZoneResolver.Resolve(null);
        }
    }

    private static async Task<bool> DelaySafe(TimeSpan delay, CancellationToken cancellationToken)
    {
        if (delay < TimeSpan.Zero) delay = TimeSpan.Zero;
        try
        {
            await Task.Delay(delay, cancellationToken);
            return true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return false;
        }
    }
}
