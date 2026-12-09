namespace AttendanceSystem.Infrastructure.Persistence;

public sealed class AppShift
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public TimeOnly StartTime { get; set; }
    public TimeOnly EndTime { get; set; }
    public int GraceMinutes { get; set; }
    /// <summary>Comma separated DayOfWeek numbers (0=Sunday). Null or empty means every day is a working day.</summary>
    public string? WorkingDays { get; set; }
    public Guid? HolidayCalendarId { get; set; }
    public AppHolidayCalendar? HolidayCalendar { get; set; }
    /// <summary>Configured unpaid break removed from worked minutes when no break pair was detected.</summary>
    public int BreakMinutes { get; set; }
    /// <summary>Optional half-day rule: worked minutes at or below this value (but above zero) produce half_day. 0 disables the rule.</summary>
    public int HalfDayThresholdMinutes { get; set; }
    public bool IsActive { get; set; } = true;
}
