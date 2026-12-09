namespace AttendanceSystem.Application.Time;

/// <summary>Resolves the single installation time zone used for every local/UTC conversion.</summary>
public interface IInstallationTimeZone
{
    Task<TimeZoneInfo> GetAsync(CancellationToken cancellationToken = default);
}

public static class TimeZoneNames
{
    public static string ResolveId(string? configured) =>
        string.IsNullOrWhiteSpace(configured) ? "Asia/Karachi" : configured.Trim();
}
