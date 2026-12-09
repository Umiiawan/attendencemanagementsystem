namespace AttendanceSystem.Worker;
public sealed class WorkerOptions
{
 public int DeviceSyncIntervalSeconds { get; set; }=30;
 public int LicenseMonitorIntervalMinutes { get; set; }=60;
 public string DailyFinalizationCron { get; set; }="55 23 * * *";
 public string BackupCron { get; set; }="0 23 * * *";
 public string BackupDirectory { get; set; }="backups";
 public int BackupRetentionDays { get; set; }=30;
 public int InitialPunchLookbackHours { get; set; }=24;
}
