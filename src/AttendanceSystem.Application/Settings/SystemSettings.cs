using System.ComponentModel.DataAnnotations;

namespace AttendanceSystem.Application.Settings;

/// <summary>Strongly typed installation settings persisted in the app_settings table.</summary>
public sealed record SystemSettingsDto(
    string CompanyName,
    string TimeZone,
    Guid? DefaultPunchPolicyId,
    Guid? DefaultShiftId,
    string DailyFinalizationCron,
    int FinalizationCatchUpDays,
    int LicenseWarningDays,
    string BackupCron,
    string BackupDirectory,
    int BackupRetentionDays,
    int DeviceSyncIntervalSeconds,
    int InitialPunchLookbackHours);

public sealed record SaveSystemSettingsRequest
{
    [Required, StringLength(100, MinimumLength = 1)] public string CompanyName { get; init; } = "Attendance System";
    [Required, StringLength(100, MinimumLength = 1)] public string TimeZone { get; init; } = SystemSettingsKeys.DefaultTimeZone;
    public Guid? DefaultPunchPolicyId { get; init; }
    public Guid? DefaultShiftId { get; init; }
    [Required, StringLength(100, MinimumLength = 1)] public string DailyFinalizationCron { get; init; } = "15 0 * * *";
    [Range(1, 31)] public int FinalizationCatchUpDays { get; init; } = 3;
    [Range(0, 365)] public int LicenseWarningDays { get; init; } = 15;
    [Required, StringLength(100, MinimumLength = 1)] public string BackupCron { get; init; } = "0 23 * * *";
    [Required, StringLength(260, MinimumLength = 1)] public string BackupDirectory { get; init; } = "backups";
    [Range(1, 3650)] public int BackupRetentionDays { get; init; } = 30;
    [Range(1, 3600)] public int DeviceSyncIntervalSeconds { get; init; } = 30;
    [Range(1, 720)] public int InitialPunchLookbackHours { get; init; } = 24;
}

public static class SystemSettingsKeys
{
    public const string DefaultTimeZone = "Asia/Karachi";
    public const string CompanyName = "CompanyName";
    public const string TimeZone = "TimeZone";
    public const string DefaultPunchPolicyId = "DefaultPunchPolicyId";
    public const string DefaultShiftId = "DefaultShiftId";
    public const string DailyFinalizationCron = "DailyFinalizationCron";
    public const string FinalizationCatchUpDays = "FinalizationCatchUpDays";
    public const string LicenseWarningDays = "LicenseWarningDays";
    public const string BackupCron = "BackupCron";
    public const string BackupDirectory = "BackupDirectory";
    public const string BackupRetentionDays = "BackupRetentionDays";
    public const string DeviceSyncIntervalSeconds = "DeviceSyncIntervalSeconds";
    public const string InitialPunchLookbackHours = "InitialPunchLookbackHours";

    public static readonly string[] All =
    [
        CompanyName, TimeZone, DefaultPunchPolicyId, DefaultShiftId, DailyFinalizationCron,
        FinalizationCatchUpDays, LicenseWarningDays, BackupCron, BackupDirectory,
        BackupRetentionDays, DeviceSyncIntervalSeconds, InitialPunchLookbackHours
    ];
}

public interface ISystemSettingsService
{
    Task<SystemSettingsDto> GetAsync(CancellationToken cancellationToken = default);
    Task<string> GetTimeZoneIdAsync(CancellationToken cancellationToken = default);
    Task<Guid?> GetDefaultPunchPolicyIdAsync(CancellationToken cancellationToken = default);
    Task<Guid?> GetDefaultShiftIdAsync(CancellationToken cancellationToken = default);
    Task<int> GetLicenseWarningDaysAsync(CancellationToken cancellationToken = default);
    Task<SystemSettingsDto> SaveAsync(SaveSystemSettingsRequest request, CancellationToken cancellationToken = default);
    /// <summary>Creates missing default settings rows without touching existing values. Used by setup and migrations.</summary>
    Task EnsureDefaultsAsync(CancellationToken cancellationToken = default);
}
