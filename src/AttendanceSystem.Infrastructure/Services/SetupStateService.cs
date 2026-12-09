using AttendanceSystem.Application.Settings;
using AttendanceSystem.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AttendanceSystem.Infrastructure.Services;

public sealed record SetupStateDto(bool CompanyConfigured, bool TimeZoneConfigured, bool LicenseActive,
    bool DepartmentConfigured, bool ShiftConfigured, bool PunchPolicyConfigured, bool EmployeeConfigured,
    bool DeviceConfigured, string? CompletedAt, string? CurrentStep)
{
    public bool BasicComplete => CompanyConfigured && TimeZoneConfigured && DepartmentConfigured && ShiftConfigured && PunchPolicyConfigured;
}

public sealed record SetupProgressRequest(string Step, bool Completed);

/// <summary>Persists first-run progress so the wizard can resume after a restart without inventing state.</summary>
public sealed class SetupStateService(AppDbContext db, ISystemSettingsService settings, Application.Licensing.ILicenseService license)
{
    public const string CompletedKey = "SetupWizardCompletedAt";
    public const string StepKey = "SetupWizardStep";
    private static readonly string[] Steps = ["company", "timezone", "licence", "department", "shift", "policy", "employee", "device", "finish"];

    public async Task<SetupStateDto> GetAsync(CancellationToken cancellationToken)
    {
        var configuration = await settings.GetAsync(cancellationToken);
        var status = await license.GetStatusAsync(cancellationToken);
        var rows = await db.Settings.AsNoTracking()
            .Where(x => x.Key == CompletedKey || x.Key == StepKey)
            .ToDictionaryAsync(x => x.Key, x => x.Value, cancellationToken);
        return new SetupStateDto(
            !string.IsNullOrWhiteSpace(configuration.CompanyName) && configuration.CompanyName != "Attendance System",
            !string.IsNullOrWhiteSpace(configuration.TimeZone),
            status.Status is "Active" or "Grace",
            await db.Departments.AnyAsync(cancellationToken),
            await db.Shifts.AnyAsync(cancellationToken),
            await db.PunchPolicies.AnyAsync(cancellationToken),
            await db.Employees.AnyAsync(cancellationToken),
            await db.Devices.AnyAsync(cancellationToken),
            rows.GetValueOrDefault(CompletedKey),
            rows.GetValueOrDefault(StepKey));
    }

    public async Task<SetupStateDto> SaveProgressAsync(SetupProgressRequest request, CancellationToken cancellationToken)
    {
        var step = request.Step.Trim().ToLowerInvariant();
        if (!Steps.Contains(step)) throw new ArgumentException("Unknown setup step.", nameof(request));
        await SetAsync(StepKey, step, cancellationToken);
        if (request.Completed) await SetAsync(CompletedKey, DateTimeOffset.UtcNow.ToString("O"), cancellationToken);
        return await GetAsync(cancellationToken);
    }

    private async Task SetAsync(string key, string value, CancellationToken cancellationToken)
    {
        var row = await db.Settings.SingleOrDefaultAsync(x => x.Key == key, cancellationToken);
        if (row is null) db.Settings.Add(new AppSetting { Key = key, Value = value, UpdatedAt = DateTimeOffset.UtcNow });
        else { row.Value = value; row.UpdatedAt = DateTimeOffset.UtcNow; }
        await db.SaveChangesAsync(cancellationToken);
    }
}
