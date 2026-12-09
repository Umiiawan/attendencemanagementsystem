namespace AttendanceSystem.Application.Access;

public enum AccessDecisionSource { Override, AccessLevel, NoAssignment, OutsideSchedule, Holiday, TimeZoneMissing }
public sealed record AccessDecision(bool Allowed, AccessDecisionSource Source, string Reason)
{
    public static AccessDecision Allow(AccessDecisionSource source, string reason) => new(true, source, reason);
    public static AccessDecision Deny(AccessDecisionSource source, string reason) => new(false, source, reason);
}

public sealed record AccessTimeZoneWindow(Guid TimeZoneId, bool Is24_7, IReadOnlyList<AccessScheduleWindow> Schedules, bool IsHoliday);
public sealed record AccessScheduleWindow(int DayOfWeek, TimeOnly Start, TimeOnly End, bool IsOvernight);

/// <summary>
/// Evaluates application-configured access. This is what the product believes should happen; it is NOT proof
/// that a device enforced the same rule. Hardware synchronization state is tracked separately.
/// </summary>
public interface IAccessDecisionService
{
    Task<AccessDecision> EvaluateDoorAccessAsync(Guid employeeId, Guid doorId, DateTimeOffset at, CancellationToken cancellationToken);
    Task<AccessTimeZoneWindow?> GetTimeZoneWindowAsync(Guid accessLevelId, DateOnly localDate, CancellationToken cancellationToken);
}
