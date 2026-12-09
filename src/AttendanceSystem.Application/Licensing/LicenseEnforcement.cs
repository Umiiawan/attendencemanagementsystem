namespace AttendanceSystem.Application.Licensing;

public enum LicenseMode { Active, Grace, ExpiredReadOnly, ClockRollback, NoLicense }

/// <summary>
/// Release policy derived once from the license status. Passive attendance/security ingestion, calculation,
/// backups, historical reporting and renewal must keep working in every mode; management configuration and
/// ordinary remote door commands are blocked in restricted modes.
/// </summary>
public sealed record LicenseEnforcement(
    LicenseMode Mode,
    bool AllowPassiveIngestion,
    bool AllowManagementWrites,
    bool AllowDoorControl,
    bool AllowBackup,
    bool AllowReporting,
    bool AllowRenewal,
    int DaysRemaining,
    string? Message)
{
    public bool IsRestricted => !AllowManagementWrites;
}

public interface ILicenseEnforcement
{
    Task<LicenseEnforcement> GetAsync(CancellationToken cancellationToken = default);
}
