using AttendanceSystem.Application.Settings;
using AttendanceSystem.Infrastructure.Services;
using Cronos;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace AttendanceSystem.Worker.Workers;

public sealed class BackupWorker(IServiceScopeFactory scopes, IOptions<WorkerOptions> options, ILogger<BackupWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            string cron;
            try
            {
                using var scope = scopes.CreateScope();
                cron = (await scope.ServiceProvider.GetRequiredService<ISystemSettingsService>().GetAsync(stoppingToken)).BackupCron;
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                cron = options.Value.BackupCron;
                logger.LogWarning(exception, "Using worker backup cron because settings could not be read");
            }

            CronExpression schedule;
            try { schedule = CronExpression.Parse(cron, CronFormat.Standard); }
            catch (CronFormatException exception)
            {
                logger.LogCritical(exception, "Invalid backup cron {Cron}; backup worker stopped", cron);
                return;
            }

            var next = schedule.GetNextOccurrence(DateTimeOffset.UtcNow, TimeZoneInfo.Local);
            if (next is null) { await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken); continue; }
            try { await Task.Delay(next.Value - DateTimeOffset.UtcNow, stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }

            try
            {
                using var scope = scopes.CreateScope();
                var outcome = await scope.ServiceProvider.GetRequiredService<BackupService>().RunAsync(stoppingToken);
                if (outcome.Succeeded) logger.LogInformation("Scheduled backup verified at {Path}", outcome.Path);
                else logger.LogError("Scheduled backup failed: {Message}", outcome.Message);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception exception) { logger.LogError(exception, "Backup cycle failed; the next schedule will retry"); }
        }
    }
}
