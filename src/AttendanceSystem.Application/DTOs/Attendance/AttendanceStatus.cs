namespace AttendanceSystem.Application.DTOs.Attendance;

/// <summary>
/// Single status vocabulary shared by the engine, API filters, reports and the dashboard.
/// <c>leave</c> is intentionally absent: no approved-leave source exists yet, so the engine must not invent it.
/// </summary>
public static class AttendanceStatus
{
    public const string Present = "present";
    public const string Late = "late";
    public const string Absent = "absent";
    public const string Incomplete = "incomplete";
    public const string HalfDay = "half_day";
    public const string Holiday = "holiday";

    public static readonly string[] All = [Present, Late, Absent, Incomplete, HalfDay, Holiday];
    public static bool IsValid(string? value) => value is not null && All.Contains(value.Trim().ToLowerInvariant());
}
