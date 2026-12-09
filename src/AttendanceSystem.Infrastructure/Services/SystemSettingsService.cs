using System.Globalization;
using AttendanceSystem.Application.Abstractions;
using AttendanceSystem.Application.Settings;
using AttendanceSystem.Infrastructure.Persistence;
using AttendanceSystem.Infrastructure.Time;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace AttendanceSystem.Infrastructure.Services;

public sealed class SystemSettingsService(AppDbContext db, IAuditService audit, ILogger<SystemSettingsService> logger) : ISystemSettingsService
{
    private static readonly IReadOnlyDictionary<string, string> Defaults = new Dictionary<string, string>
    {
        [SystemSettingsKeys.CompanyName] = "Attendance System",
        [SystemSettingsKeys.TimeZone] = SystemSettingsKeys.DefaultTimeZone,
        [SystemSettingsKeys.DailyFinalizationCron] = "15 0 * * *",
        [SystemSettingsKeys.FinalizationCatchUpDays] = "3",
        [SystemSettingsKeys.LicenseWarningDays] = "15",
        [SystemSettingsKeys.BackupCron] = "0 23 * * *",
        [SystemSettingsKeys.BackupDirectory] = "backups",
        [SystemSettingsKeys.BackupRetentionDays] = "30",
        [SystemSettingsKeys.DeviceSyncIntervalSeconds] = "30",
        [SystemSettingsKeys.InitialPunchLookbackHours] = "24"
    };

    public async Task<SystemSettingsDto> GetAsync(CancellationToken cancellationToken = default)
    {
        var rows = await db.Settings.AsNoTracking().ToDictionaryAsync(x => x.Key, x => x.Value, cancellationToken);
        string Get(string key)
            => rows.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value)
                ? value
                : Defaults.TryGetValue(key, out var fallback) ? fallback : string.Empty;
        int GetInt(string key, int min, int max)
        {
            if (int.TryParse(Get(key), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
                return Math.Clamp(parsed, min, max);
            return Defaults.TryGetValue(key, out var fallback) && int.TryParse(fallback, out var defaultValue) ? defaultValue : min;
        }
        Guid? GetGuid(string key)
            => Guid.TryParse(Get(key), out var parsed) ? parsed : null;

        return new SystemSettingsDto(
            Get(SystemSettingsKeys.CompanyName),
            TimeZoneResolver.TryResolve(Get(SystemSettingsKeys.TimeZone), out _, out var zoneId) ? zoneId : SystemSettingsKeys.DefaultTimeZone,
            GetGuid(SystemSettingsKeys.DefaultPunchPolicyId),
            GetGuid(SystemSettingsKeys.DefaultShiftId),
            Get(SystemSettingsKeys.DailyFinalizationCron),
            GetInt(SystemSettingsKeys.FinalizationCatchUpDays, 1, 31),
            GetInt(SystemSettingsKeys.LicenseWarningDays, 0, 365),
            Get(SystemSettingsKeys.BackupCron),
            Get(SystemSettingsKeys.BackupDirectory),
            GetInt(SystemSettingsKeys.BackupRetentionDays, 1, 3650),
            GetInt(SystemSettingsKeys.DeviceSyncIntervalSeconds, 1, 3600),
            GetInt(SystemSettingsKeys.InitialPunchLookbackHours, 1, 720));
    }

    public async Task<string> GetTimeZoneIdAsync(CancellationToken cancellationToken = default)
        => (await GetAsync(cancellationToken)).TimeZone;

    public async Task<Guid?> GetDefaultPunchPolicyIdAsync(CancellationToken cancellationToken = default)
        => (await GetAsync(cancellationToken)).DefaultPunchPolicyId;

    public async Task<Guid?> GetDefaultShiftIdAsync(CancellationToken cancellationToken = default)
        => (await GetAsync(cancellationToken)).DefaultShiftId;

    public async Task<int> GetLicenseWarningDaysAsync(CancellationToken cancellationToken = default)
        => (await GetAsync(cancellationToken)).LicenseWarningDays;

    public async Task<SystemSettingsDto> SaveAsync(SaveSystemSettingsRequest request, CancellationToken cancellationToken = default)
    {
        var settings = Validate(request);
        var now = DateTimeOffset.UtcNow;
        var existing = await db.Settings.ToDictionaryAsync(x => x.Key, x => x, cancellationToken);
        var values = ToValues(settings);
        foreach (var (key, value) in values)
        {
            if (existing.TryGetValue(key, out var row)) { row.Value = value; row.UpdatedAt = now; }
            else db.Settings.Add(new AppSetting { Key = key, Value = value, UpdatedAt = now });
        }
        await db.SaveChangesAsync(cancellationToken);
        try
        {
            await audit.LogAsync("settings.update", "SystemSettings", null, new { settings.CompanyName, settings.TimeZone, settings.DefaultPunchPolicyId, settings.DefaultShiftId }, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogWarning(exception, "Unable to write settings audit event");
        }
        return settings;
    }

    public async Task EnsureDefaultsAsync(CancellationToken cancellationToken = default)
    {
        var existing = await db.Settings.Select(x => x.Key).ToListAsync(cancellationToken);
        var now = DateTimeOffset.UtcNow;
        foreach (var (key, value) in Defaults)
            if (!existing.Contains(key, StringComparer.Ordinal))
                db.Settings.Add(new AppSetting { Key = key, Value = value, UpdatedAt = now });
        await db.SaveChangesAsync(cancellationToken);
    }

    private static SystemSettingsDto Validate(SaveSystemSettingsRequest request)
    {
        var timeZone = request.TimeZone?.Trim() ?? string.Empty;
        if (!TimeZoneResolver.TryResolve(timeZone, out _, out var normalizedZone))
            throw new ArgumentException("Time zone is not recognised. Use an IANA (Asia/Karachi) or Windows (Pakistan Standard Time) identifier.", nameof(request));
        ValidateCron(request.DailyFinalizationCron, "Daily finalization");
        ValidateCron(request.BackupCron, "Backup");
        var directory = request.BackupDirectory?.Trim() ?? string.Empty;
        if (directory.Length == 0) throw new ArgumentException("Backup directory is required.", nameof(request));
        return new SystemSettingsDto(
            request.CompanyName.Trim(), normalizedZone, request.DefaultPunchPolicyId, request.DefaultShiftId,
            request.DailyFinalizationCron.Trim(), request.FinalizationCatchUpDays, request.LicenseWarningDays,
            request.BackupCron.Trim(), directory, request.BackupRetentionDays,
            request.DeviceSyncIntervalSeconds, request.InitialPunchLookbackHours);
    }

    private static void ValidateCron(string? expression, string label)
    {
        var fields = expression?.Split(' ', StringSplitOptions.RemoveEmptyEntries) ?? [];
        if (fields.Length != 5 || fields.Any(field => field.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '*' or '/' or ',' or '-' or '?' or '#' or 'L' or 'W'))))
            throw new ArgumentException($"{label} cron expression must have five fields (minute hour day month weekday).", nameof(expression));
    }

    private static Dictionary<string, string> ToValues(SystemSettingsDto settings) => new(StringComparer.Ordinal)
    {
        [SystemSettingsKeys.CompanyName] = settings.CompanyName,
        [SystemSettingsKeys.TimeZone] = settings.TimeZone,
        [SystemSettingsKeys.DefaultPunchPolicyId] = settings.DefaultPunchPolicyId?.ToString() ?? string.Empty,
        [SystemSettingsKeys.DefaultShiftId] = settings.DefaultShiftId?.ToString() ?? string.Empty,
        [SystemSettingsKeys.DailyFinalizationCron] = settings.DailyFinalizationCron,
        [SystemSettingsKeys.FinalizationCatchUpDays] = settings.FinalizationCatchUpDays.ToString(CultureInfo.InvariantCulture),
        [SystemSettingsKeys.LicenseWarningDays] = settings.LicenseWarningDays.ToString(CultureInfo.InvariantCulture),
        [SystemSettingsKeys.BackupCron] = settings.BackupCron,
        [SystemSettingsKeys.BackupDirectory] = settings.BackupDirectory,
        [SystemSettingsKeys.BackupRetentionDays] = settings.BackupRetentionDays.ToString(CultureInfo.InvariantCulture),
        [SystemSettingsKeys.DeviceSyncIntervalSeconds] = settings.DeviceSyncIntervalSeconds.ToString(CultureInfo.InvariantCulture),
        [SystemSettingsKeys.InitialPunchLookbackHours] = settings.InitialPunchLookbackHours.ToString(CultureInfo.InvariantCulture)
    };
}
