using AttendanceSystem.Application.Settings;
using AttendanceSystem.Application.Time;

namespace AttendanceSystem.Infrastructure.Time;

/// <summary>
/// Central local/UTC conversion rules for the whole installation.
/// Every attendance boundary, report date and worker schedule goes through this type so the
/// application never labels wall-clock shift times as UTC.
/// </summary>
public static class TimeZoneResolver
{
    public const string FallbackId = SystemSettingsKeys.DefaultTimeZone;

    private static readonly Dictionary<string, string> Aliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["PKT"] = "Asia/Karachi",
        ["Pakistan Standard Time"] = "Asia/Karachi",
        ["Karachi"] = "Asia/Karachi",
        ["UTC"] = "UTC",
        ["GMT"] = "UTC",
        ["Z"] = "UTC"
    };

    public static bool TryResolve(string? id, out TimeZoneInfo zone, out string normalizedId)
    {
        normalizedId = string.IsNullOrWhiteSpace(id) ? FallbackId : id.Trim();
        if (Aliases.TryGetValue(normalizedId, out var alias)) normalizedId = alias;
        try
        {
            zone = TimeZoneInfo.FindSystemTimeZoneById(normalizedId);
            return true;
        }
        catch (Exception exception) when (exception is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            zone = TimeZoneInfo.Utc;
            return false;
        }
    }

    public static TimeZoneInfo Resolve(string? id)
    {
        if (TryResolve(id, out var zone, out _)) return zone;
        return TryResolve(FallbackId, out var fallback, out _) ? fallback : TimeZoneInfo.Utc;
    }

    /// <summary>UTC instant → installation-local date.</summary>
    public static DateOnly ToLocalDate(TimeZoneInfo zone, DateTimeOffset instant)
        => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(instant, zone).DateTime);

    /// <summary>Converts a local wall-clock time on a local date to a UTC instant, tolerating DST gaps.</summary>
    public static DateTimeOffset LocalToUtc(TimeZoneInfo zone, DateOnly date, TimeOnly time)
        => LocalToUtc(zone, date.ToDateTime(time));

    private static DateTimeOffset LocalToUtc(TimeZoneInfo zone, DateTime local)
    {
        var value = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);

        // Spring-forward gap: the requested wall-clock time does not exist. Move forward in
        // one-minute steps until a valid instant is found (at most two hours).
        for (var i = 0; i < 120 && zone.IsInvalidTime(value); i++) value = value.AddMinutes(1);

        if (zone.IsInvalidTime(value))
        {
            var offset = zone.GetUtcOffset(value);
            return new DateTimeOffset(DateTime.SpecifyKind(value - offset, DateTimeKind.Utc));
        }

        if (zone.IsAmbiguousTime(value))
        {
            // Fall-back overlap: pick the earliest UTC instant so nobody is marked late because of DST.
            var offset = zone.GetAmbiguousTimeOffsets(value).Max();
            return new DateTimeOffset(DateTime.SpecifyKind(value - offset, DateTimeKind.Utc));
        }

        return new DateTimeOffset(DateTime.SpecifyKind(TimeZoneInfo.ConvertTimeToUtc(value, zone), DateTimeKind.Utc));
    }

    /// <summary>
    /// Local shift window for an attendance date. End time at or before start time means the shift
    /// ends on the following local day.
    /// </summary>
    public static (DateTimeOffset Start, DateTimeOffset End) ShiftWindow(TimeZoneInfo zone, DateOnly date, TimeOnly start, TimeOnly end)
    {
        var startUtc = LocalToUtc(zone, date, start);
        var endDate = end <= start ? date.AddDays(1) : date;
        var endUtc = LocalToUtc(zone, endDate, end);
        if (endUtc <= startUtc) endUtc = endUtc.AddDays(1);
        return (startUtc, endUtc);
    }

    /// <summary>Full local day as a half-open UTC range [start, end).</summary>
    public static (DateTimeOffset Start, DateTimeOffset End) LocalDayWindow(TimeZoneInfo zone, DateOnly date)
    {
        var start = LocalToUtc(zone, date, TimeOnly.MinValue);
        var end = LocalToUtc(zone, date.AddDays(1), TimeOnly.MinValue);
        if (end <= start) end = start.AddDays(1);
        return (start, end);
    }
}

public sealed class InstallationTimeZone(ISystemSettingsService settings) : IInstallationTimeZone
{
    public async Task<TimeZoneInfo> GetAsync(CancellationToken cancellationToken = default)
        => TimeZoneResolver.Resolve(await settings.GetTimeZoneIdAsync(cancellationToken));
}
