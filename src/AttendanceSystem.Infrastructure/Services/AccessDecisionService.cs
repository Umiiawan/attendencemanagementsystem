using AttendanceSystem.Application.Access;
using AttendanceSystem.Application.Time;
using AttendanceSystem.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace AttendanceSystem.Infrastructure.Services;

/// <summary>
/// Application-side access evaluation: employee overrides → access level doors → time zone schedule and
/// holiday restrictions. Hardware enforcement is tracked separately and is never inferred from this result.
/// </summary>
public sealed class AccessDecisionService(AppDbContext db, IInstallationTimeZone timeZone) : IAccessDecisionService
{
    public async Task<AccessDecision> EvaluateDoorAccessAsync(Guid employeeId, Guid doorId, DateTimeOffset at, CancellationToken cancellationToken)
    {
        var employee = await db.Employees.AsNoTracking()
            .Where(x => x.Id == employeeId)
            .Select(x => new { x.Id, x.Status, x.AccessLevelId })
            .SingleOrDefaultAsync(cancellationToken);
        if (employee is null) return AccessDecision.Deny(AccessDecisionSource.NoAssignment, "Employee was not found.");
        if (employee.Status != "active") return AccessDecision.Deny(AccessDecisionSource.NoAssignment, "Employee is not active.");

        var overrideRow = await db.EmployeeDoorOverrides.AsNoTracking()
            .Where(x => x.EmployeeId == employeeId && x.DoorId == doorId
                && (x.ValidFrom == null || x.ValidFrom <= at) && (x.ValidTo == null || x.ValidTo >= at))
            .OrderByDescending(x => x.ValidFrom ?? DateTimeOffset.MinValue)
            .FirstOrDefaultAsync(cancellationToken);
        if (overrideRow is not null)
            return overrideRow.Allowed
                ? AccessDecision.Allow(AccessDecisionSource.Override, $"Temporary override grants access until {overrideRow.ValidTo:u}.")
                : AccessDecision.Deny(AccessDecisionSource.Override, overrideRow.Reason ?? "Temporary override denies access.");

        if (employee.AccessLevelId is not Guid levelId)
            return AccessDecision.Deny(AccessDecisionSource.NoAssignment, "Employee has no access level.");

        var level = await db.AccessLevels.AsNoTracking().Where(x => x.Id == levelId)
            .Select(x => new { x.Id, x.TimeZoneId }).SingleOrDefaultAsync(cancellationToken);
        if (level is null) return AccessDecision.Deny(AccessDecisionSource.NoAssignment, "Access level no longer exists.");

        var doorLinked = await db.AccessLevelDoors.AnyAsync(x => x.AccessLevelId == levelId && x.DoorId == doorId, cancellationToken);
        if (!doorLinked) return AccessDecision.Deny(AccessDecisionSource.AccessLevel, "Access level does not include this door.");

        if (level.TimeZoneId is not Guid zoneId)
            return AccessDecision.Allow(AccessDecisionSource.AccessLevel, "Access level grants the door with no time restriction.");

        var zone = await db.TimeZones.AsNoTracking().Where(x => x.Id == zoneId)
            .Select(x => new { x.Id, x.Is24_7, x.HolidayCalendarId }).SingleOrDefaultAsync(cancellationToken);
        if (zone is null) return AccessDecision.Allow(AccessDecisionSource.TimeZoneMissing, "Assigned time zone no longer exists; access level applies.");

        var installationZone = await timeZone.GetAsync(cancellationToken);
        var local = TimeZoneInfo.ConvertTime(at, installationZone);
        var localDate = DateOnly.FromDateTime(local.DateTime);
        if (zone.HolidayCalendarId is Guid calendarId
            && await db.Holidays.AnyAsync(x => x.CalendarId == calendarId && x.Date == localDate, cancellationToken))
            return AccessDecision.Deny(AccessDecisionSource.Holiday, "Access is not permitted on a configured holiday.");

        if (zone.Is24_7) return AccessDecision.Allow(AccessDecisionSource.AccessLevel, "Access level grants 24/7 door access.");

        var schedules = await db.TimeZoneSchedules.AsNoTracking().Where(x => x.TimeZoneId == zoneId)
            .Select(x => new { x.DayOfWeek, x.StartTime, x.EndTime }).ToListAsync(cancellationToken);
        var time = TimeOnly.FromDateTime(local.DateTime);
        var previousDay = (int)local.Date.AddDays(-1).DayOfWeek;
        foreach (var schedule in schedules)
        {
            var overnight = schedule.EndTime <= schedule.StartTime;
            if (schedule.DayOfWeek == (int)local.DayOfWeek && time >= schedule.StartTime && (!overnight && time < schedule.EndTime || overnight))
                return AccessDecision.Allow(AccessDecisionSource.AccessLevel, "Inside a configured access schedule.");
            if (overnight && schedule.DayOfWeek == previousDay && time < schedule.EndTime)
                return AccessDecision.Allow(AccessDecisionSource.AccessLevel, "Inside an overnight access schedule.");
        }

        return AccessDecision.Deny(AccessDecisionSource.OutsideSchedule, "Outside the configured weekly access schedule.");
    }

    public async Task<AccessTimeZoneWindow?> GetTimeZoneWindowAsync(Guid accessLevelId, DateOnly localDate, CancellationToken cancellationToken)
    {
        var level = await db.AccessLevels.AsNoTracking().Where(x => x.Id == accessLevelId)
            .Select(x => new { x.TimeZoneId }).SingleOrDefaultAsync(cancellationToken);
        if (level?.TimeZoneId is not Guid zoneId) return null;
        var zone = await db.TimeZones.AsNoTracking().Where(x => x.Id == zoneId)
            .Select(x => new { x.Id, x.Is24_7, x.HolidayCalendarId }).SingleOrDefaultAsync(cancellationToken);
        if (zone is null) return null;
        var schedules = await db.TimeZoneSchedules.AsNoTracking().Where(x => x.TimeZoneId == zoneId)
            .OrderBy(x => x.DayOfWeek).ToListAsync(cancellationToken);
        var holiday = zone.HolidayCalendarId is Guid calendarId
            && await db.Holidays.AnyAsync(x => x.CalendarId == calendarId && x.Date == localDate, cancellationToken);
        return new AccessTimeZoneWindow(zone.Id, zone.Is24_7,
            schedules.Select(x => new AccessScheduleWindow(x.DayOfWeek, x.StartTime, x.EndTime, x.EndTime <= x.StartTime)).ToList(), holiday);
    }
}
