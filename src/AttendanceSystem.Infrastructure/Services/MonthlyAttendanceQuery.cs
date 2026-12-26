using AttendanceSystem.Application.DTOs.Attendance;
using AttendanceSystem.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AttendanceSystem.Infrastructure.Services;

/// <summary>Canonical read-only monthly aggregation; late and half-day count as attended days.</summary>
internal static class MonthlyAttendanceQuery
{
    internal static IQueryable<MonthlyAttendanceAggregate> Create(AppDbContext db, DateOnly fromDate, DateOnly toDate,
        Guid? departmentId, Guid? employeeId)
    {
        var source = from s in db.AttendanceSummaries.AsNoTracking()
                     join e in db.Employees.AsNoTracking() on s.EmployeeId equals e.Id
                     join d0 in db.Departments.AsNoTracking() on e.DepartmentId equals d0.Id into departments
                     from d in departments.DefaultIfEmpty()
                     where s.Date >= fromDate && s.Date <= toDate
                     select new { s, e, Department = d == null ? null : d.Name };
        if (departmentId.HasValue) source = source.Where(x => x.e.DepartmentId == departmentId.Value);
        if (employeeId.HasValue) source = source.Where(x => x.e.Id == employeeId.Value);
        return source.GroupBy(x => new { x.s.Date.Year, x.s.Date.Month, x.e.Id, x.e.EmpCode, x.e.FullName, x.e.DepartmentId, x.Department })
            .Select(g => new MonthlyAttendanceAggregate
            {
                Year = g.Key.Year, Month = g.Key.Month, EmployeeId = g.Key.Id, EmployeeCode = g.Key.EmpCode,
                EmployeeName = g.Key.FullName, DepartmentId = g.Key.DepartmentId, Department = g.Key.Department,
                RecordedDays = g.Count(),
                PresentDays = g.Count(x => x.s.Status == AttendanceStatus.Present || x.s.Status == AttendanceStatus.Late || x.s.Status == AttendanceStatus.HalfDay),
                AbsentDays = g.Count(x => x.s.Status == AttendanceStatus.Absent),
                LateDays = g.Count(x => x.s.LateMinutes > 0),
                IncompleteDays = g.Count(x => x.s.Status == AttendanceStatus.Incomplete),
                HalfDayDays = g.Count(x => x.s.Status == AttendanceStatus.HalfDay),
                HolidayDays = g.Count(x => x.s.Status == AttendanceStatus.Holiday),
                WorkMinutes = g.Sum(x => x.s.TotalWorkMinutes), BreakMinutes = g.Sum(x => x.s.TotalBreakMinutes),
                LateMinutes = g.Sum(x => x.s.LateMinutes), EarlyOutMinutes = g.Sum(x => x.s.EarlyOutMinutes),
                OvertimeMinutes = g.Sum(x => x.s.OvertimeMinutes)
            });
    }
}

internal sealed class MonthlyAttendanceAggregate
{
    public int Year { get; init; }
    public int Month { get; init; }
    public Guid EmployeeId { get; init; }
    public string EmployeeCode { get; init; } = "";
    public string EmployeeName { get; init; } = "";
    public Guid? DepartmentId { get; init; }
    public string? Department { get; init; }
    public int RecordedDays { get; init; }
    public int PresentDays { get; init; }
    public int AbsentDays { get; init; }
    public int LateDays { get; init; }
    public int IncompleteDays { get; init; }
    public int HalfDayDays { get; init; }
    public int HolidayDays { get; init; }
    public int WorkMinutes { get; init; }
    public int BreakMinutes { get; init; }
    public int LateMinutes { get; init; }
    public int EarlyOutMinutes { get; init; }
    public int OvertimeMinutes { get; init; }

    public AttendanceMonthlyRowDto ToAttendanceRow() => new(EmployeeId, EmployeeCode, EmployeeName, DepartmentId, Department,
        RecordedDays, PresentDays, AbsentDays, LateDays, IncompleteDays, HalfDayDays, HolidayDays,
        WorkMinutes, BreakMinutes, LateMinutes, EarlyOutMinutes, OvertimeMinutes);
}
