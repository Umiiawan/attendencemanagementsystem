using AttendanceSystem.Application.Licensing;
using AttendanceSystem.Application.Settings;
using AttendanceSystem.Infrastructure.Persistence;
using Microsoft.Extensions.Options;
namespace AttendanceSystem.Worker.Workers;
public sealed class LicenseMonitorWorker(IServiceScopeFactory scopes,IOptions<WorkerOptions> options,ILogger<LicenseMonitorWorker> logger):BackgroundService
{
 protected override async Task ExecuteAsync(CancellationToken stoppingToken)
 {
  using var timer=new PeriodicTimer(TimeSpan.FromMinutes(Math.Clamp(options.Value.LicenseMonitorIntervalMinutes,1,1440)));string? lastNotice=null;
  do
  {
   try
   {
    using var scope=scopes.CreateScope();var license=scope.ServiceProvider.GetRequiredService<ILicenseService>();var status=await license.GetStatusAsync(stoppingToken);
    var warningDays=await scope.ServiceProvider.GetRequiredService<ISystemSettingsService>().GetLicenseWarningDaysAsync(stoppingToken);
    if(status.IsReadOnly||status.DaysRemaining<=warningDays)
    {
     var key=$"{status.Status}:{status.DaysRemaining}";
     if(status.IsReadOnly)logger.LogWarning("License is expired or unavailable; system is read-only. Status {LicenseStatus}",status.Status);
     else logger.LogWarning("License expires in {DaysRemaining} days",status.DaysRemaining);
     if(!string.Equals(lastNotice,key,StringComparison.Ordinal)){var db=scope.ServiceProvider.GetRequiredService<AppDbContext>();db.OutboxEvents.Add(OutboxEventFactory.Create("LicenseStatusChanged",eventId=>new{status=status.Status,daysRemaining=status.DaysRemaining,eventId}));await db.SaveChangesAsync(stoppingToken);lastNotice=key;}
    }
    else lastNotice=null;
   }
   catch(OperationCanceledException)when(stoppingToken.IsCancellationRequested){break;}
   catch(Exception ex){logger.LogError(ex,"License monitoring check failed");}
  }while(await timer.WaitForNextTickAsync(stoppingToken));
 }
}
