using AttendanceSystem.Application.Licensing;
using AttendanceSystem.Application.Settings;

namespace AttendanceSystem.Infrastructure.Licensing;

/// <summary>Single source of truth for what each license mode permits. Used by the API guard and by workers.</summary>
public sealed class LicenseEnforcementService(ILicenseService license, ISystemSettingsService settings) : ILicenseEnforcement
{
    public async Task<LicenseEnforcement> GetAsync(CancellationToken cancellationToken = default)
    {
        var status = await license.GetStatusAsync(cancellationToken);
        var warningDays = await settings.GetLicenseWarningDaysAsync(cancellationToken);
        var mode = status.Status switch
        {
            "Active" => LicenseMode.Active,
            "Grace" => LicenseMode.Grace,
            "ClockRollback" => LicenseMode.ClockRollback,
            "Expired" => LicenseMode.ExpiredReadOnly,
            _ => LicenseMode.NoLicense
        };

        var restricted = mode is LicenseMode.ExpiredReadOnly or LicenseMode.ClockRollback or LicenseMode.NoLicense;
        var message = status.Message ?? (mode == LicenseMode.Grace
            ? $"License expired; grace period active ({warningDays} day warning threshold)."
            : null);

        return new AttendanceSystem.Application.Licensing.LicenseEnforcement(
            Mode: mode,
            AllowPassiveIngestion: true,
            AllowManagementWrites: !restricted,
            AllowDoorControl: !restricted,
            AllowBackup: true,
            AllowReporting: true,
            AllowRenewal: true,
            DaysRemaining: status.DaysRemaining,
            Message: message);
    }
}
