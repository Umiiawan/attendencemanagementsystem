using AttendanceSystem.Application.DTOs.Reports;
using AttendanceSystem.Application.Services;
using AttendanceSystem.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AttendanceSystem.Infrastructure.Services;

public sealed class ReportService(AppDbContext db) : IReportService
{
    private static readonly string[] AttendanceColumns = ["Date", "Employee Code", "Employee", "Department", "First In", "Last Out", "Work Minutes", "Break Minutes", "Late Minutes", "Early Out Minutes", "Overtime Minutes", "Status"];
    private static readonly string[] AccessColumns = ["Event Time", "Employee Code", "Employee", "Department", "Door", "Device", "Result", "Reason"];
    private static readonly string[] MovementColumns = ["Event Time", "Employee Code", "Employee", "Department", "Direction", "Door", "Device", "Verification"];

    public async Task<ReportTable> GenerateAsync(string type, DateOnly from, DateOnly to, Guid? departmentId, Guid? employeeId, CancellationToken cancellationToken)
    {
        var data = await QueryPageAsync(type, from, to, departmentId, employeeId, 1, int.MaxValue, cancellationToken);
        return new(data.Type, data.Columns, data.Rows);
    }

    public async Task<ReportPreviewDto> PreviewAsync(string type, DateOnly from, DateOnly to, Guid? departmentId, Guid? employeeId, int page, int pageSize, CancellationToken cancellationToken)
    {
        var data = await QueryPageAsync(type, from, to, departmentId, employeeId, page, pageSize, cancellationToken);
        return new(data.Type, from, to, data.Total, page, pageSize, (int)Math.Ceiling(data.Total / (double)pageSize), data.Columns, data.Rows);
    }

    private async Task<PageData> QueryPageAsync(string type, DateOnly fromDate, DateOnly toDate, Guid? departmentId, Guid? employeeId,
        int page, int pageSize, CancellationToken ct)
    {
        var kind = type.Trim().ToLowerInvariant();
        if (kind is "daily" or "monthly" or "late" or "absent" or "overtime")
        {
            var query = from summary in db.AttendanceSummaries.AsNoTracking()
                        join employee in db.Employees.AsNoTracking() on summary.EmployeeId equals employee.Id
                        join department0 in db.Departments.AsNoTracking() on employee.DepartmentId equals department0.Id into departments
                        from department in departments.DefaultIfEmpty()
                        where summary.Date >= fromDate && summary.Date <= toDate
                        select new { Date = summary.Date, EmployeeId = employee.Id, EmployeeCode = employee.EmpCode, EmployeeName = employee.FullName,
                            DepartmentId = employee.DepartmentId, Department = department == null ? "" : department.Name,
                            FirstIn = summary.FirstIn, LastOut = summary.LastOut, WorkMinutes = summary.TotalWorkMinutes,
                            BreakMinutes = summary.TotalBreakMinutes, LateMinutes = summary.LateMinutes, EarlyOutMinutes = summary.EarlyOutMinutes,
                            OvertimeMinutes = summary.OvertimeMinutes, Status = summary.Status,
                            ShiftStart = employee.Shift == null ? (TimeOnly?)null : employee.Shift.StartTime,
                            ShiftEnd = employee.Shift == null ? (TimeOnly?)null : employee.Shift.EndTime };
            if (departmentId.HasValue) query = query.Where(x => x.DepartmentId == departmentId.Value);
            if (employeeId.HasValue) query = query.Where(x => x.EmployeeId == employeeId.Value);
            if (kind == "late") query = query.Where(x => x.LateMinutes > 0);
            if (kind == "absent") query = query.Where(x => x.Status == "absent");
            if (kind == "overtime") query = query.Where(x => x.OvertimeMinutes > 0);

            if (kind == "monthly")
            {
                var grouped = query.GroupBy(x => new { x.Date.Year, x.Date.Month, x.EmployeeId, x.EmployeeCode, x.EmployeeName, x.Department })
                    .Select(g => new { Year = g.Key.Year, Month = g.Key.Month, EmployeeCode = g.Key.EmployeeCode, EmployeeName = g.Key.EmployeeName,
                        Department = g.Key.Department, RecordedDays = g.Count(), PresentDays = g.Count(x => x.Status == "present"),
                        AbsentDays = g.Count(x => x.Status == "absent"), LateDays = g.Count(x => x.LateMinutes > 0),
                        WorkMinutes = g.Sum(x => x.WorkMinutes), OvertimeMinutes = g.Sum(x => x.OvertimeMinutes) });
                var total = await grouped.CountAsync(ct);
                var rows = await grouped.OrderBy(x => x.Year).ThenBy(x => x.Month).ThenBy(x => x.EmployeeName)
                    .Skip(Offset(page, pageSize)).Take(pageSize).ToListAsync(ct);
                var columns = new[] { "Month", "Employee Code", "Employee", "Department", "Recorded Days", "Present Days", "Absent Days", "Late Days", "Work Minutes", "Overtime Minutes" };
                return new(kind, columns, rows.Select(x => (IReadOnlyList<string>)[$"{x.Year:D4}-{x.Month:D2}", x.EmployeeCode, x.EmployeeName,
                    x.Department, S(x.RecordedDays), S(x.PresentDays), S(x.AbsentDays), S(x.LateDays), S(x.WorkMinutes), S(x.OvertimeMinutes)]).ToArray(), total);
            }

            var count = await query.CountAsync(ct);
            var records = await query.OrderBy(x => x.Date).ThenBy(x => x.EmployeeName).Skip(Offset(page, pageSize)).Take(pageSize).ToListAsync(ct);
            var columnsForType = kind == "late"
                ? new[] { "Date", "Employee Code", "Employee", "Department", "Shift Start", "Actual Arrival", "Late Minutes" }
                : kind == "absent"
                    ? new[] { "Date", "Employee Code", "Employee", "Department", "Status" }
                    : kind == "overtime"
                        ? new[] { "Date", "Employee Code", "Employee", "Department", "Scheduled Minutes", "Actual Work Minutes", "Overtime Minutes" }
                        : AttendanceColumns;
            IReadOnlyList<IReadOnlyList<string>> attendanceRows = kind switch
            {
                "late" => records.Select(x => (IReadOnlyList<string>)[x.Date.ToString("yyyy-MM-dd"), x.EmployeeCode, x.EmployeeName, x.Department,
                    x.ShiftStart?.ToString("HH:mm") ?? "", Fmt(x.FirstIn), S(x.LateMinutes)]).ToArray(),
                "absent" => records.Select(x => (IReadOnlyList<string>)[x.Date.ToString("yyyy-MM-dd"), x.EmployeeCode, x.EmployeeName, x.Department, x.Status]).ToArray(),
                "overtime" => records.Select(x => (IReadOnlyList<string>)[x.Date.ToString("yyyy-MM-dd"), x.EmployeeCode, x.EmployeeName, x.Department,
                    S(ScheduledMinutes(x.ShiftStart, x.ShiftEnd)), S(x.WorkMinutes), S(x.OvertimeMinutes)]).ToArray(),
                _ => records.Select(x => (IReadOnlyList<string>)[x.Date.ToString("yyyy-MM-dd"), x.EmployeeCode, x.EmployeeName, x.Department,
                    Fmt(x.FirstIn), Fmt(x.LastOut), S(x.WorkMinutes), S(x.BreakMinutes), S(x.LateMinutes), S(x.EarlyOutMinutes), S(x.OvertimeMinutes), x.Status]).ToArray()
            };
            return new(kind, columnsForType, attendanceRows, count);
        }

        var start = new DateTimeOffset(fromDate.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        var end = new DateTimeOffset(toDate.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        if (kind is "access-log" or "denied-access")
        {
            var query = from ev in db.DoorEvents.AsNoTracking()
                        join employee0 in db.Employees.AsNoTracking() on ev.EmployeeId equals employee0.Id into employeeSet
                        from employee in employeeSet.DefaultIfEmpty()
                        join department0 in db.Departments.AsNoTracking() on employee!.DepartmentId equals department0.Id into departmentSet
                        from department in departmentSet.DefaultIfEmpty()
                        join door0 in db.Doors.AsNoTracking() on ev.DoorId equals door0.Id into doorSet
                        from door in doorSet.DefaultIfEmpty()
                        join device0 in db.Devices.AsNoTracking() on ev.DeviceId equals device0.Id into deviceSet
                        from device in deviceSet.DefaultIfEmpty()
                        where ev.EventTime >= start && ev.EventTime < end
                        select new { EventTime = ev.EventTime, EmployeeId = ev.EmployeeId, EmployeeCode = employee == null ? "" : employee.EmpCode,
                            EmployeeName = employee == null ? "" : employee.FullName, DepartmentId = employee == null ? null : employee.DepartmentId,
                            Department = department == null ? "" : department.Name, Door = door == null ? "" : door.Name,
                            Device = device == null ? "" : device.Name, Result = ev.Result, Reason = ev.Reason };
            if (kind == "denied-access") query = query.Where(x => x.Result == "denied");
            if (departmentId.HasValue) query = query.Where(x => x.DepartmentId == departmentId.Value);
            if (employeeId.HasValue) query = query.Where(x => x.EmployeeId == employeeId.Value);
            var total = await query.CountAsync(ct);
            var records = await query.OrderBy(x => x.EventTime).Skip(Offset(page, pageSize)).Take(pageSize).ToListAsync(ct);
            return new(kind, AccessColumns, records.Select(x => (IReadOnlyList<string>)[Fmt(x.EventTime), x.EmployeeCode, x.EmployeeName,
                x.Department, x.Door, x.Device, x.Result, x.Reason ?? ""]).ToArray(), total);
        }

        if (kind == "movement")
        {
            var query = from log in db.AttendanceLogs.AsNoTracking()
                        join employee0 in db.Employees.AsNoTracking() on log.EmployeeId equals employee0.Id into employeeSet
                        from employee in employeeSet.DefaultIfEmpty()
                        join department0 in db.Departments.AsNoTracking() on employee!.DepartmentId equals department0.Id into departmentSet
                        from department in departmentSet.DefaultIfEmpty()
                        join door0 in db.Doors.AsNoTracking() on log.DoorId equals door0.Id into doorSet
                        from door in doorSet.DefaultIfEmpty()
                        join device0 in db.Devices.AsNoTracking() on log.DeviceId equals device0.Id into deviceSet
                        from device in deviceSet.DefaultIfEmpty()
                        where log.PunchTime >= start && log.PunchTime < end
                        select new { EventTime = log.PunchTime, EmployeeId = log.EmployeeId, EmployeeCode = employee == null ? "" : employee.EmpCode,
                            EmployeeName = employee == null ? "" : employee.FullName, DepartmentId = employee == null ? null : employee.DepartmentId,
                            Department = department == null ? "" : department.Name, Direction = log.Direction, Door = door == null ? "" : door.Name,
                            Device = device == null ? "" : device.Name, VerificationType = log.VerificationType };
            if (departmentId.HasValue) query = query.Where(x => x.DepartmentId == departmentId.Value);
            if (employeeId.HasValue) query = query.Where(x => x.EmployeeId == employeeId.Value);
            var total = await query.CountAsync(ct);
            var records = await query.OrderBy(x => x.EventTime).Skip(Offset(page, pageSize)).Take(pageSize).ToListAsync(ct);
            return new(kind, MovementColumns, records.Select(x => (IReadOnlyList<string>)[Fmt(x.EventTime), x.EmployeeCode, x.EmployeeName,
                x.Department, x.Direction, x.Door, x.Device, x.VerificationType]).ToArray(), total);
        }
        throw new ArgumentException("Unsupported report type.", nameof(type));
    }

    private static int Offset(int page, int pageSize) => checked((int)Math.Min(((long)page - 1) * pageSize, int.MaxValue));
    private static int ScheduledMinutes(TimeOnly? start, TimeOnly? end) => start is null || end is null ? 0 : (int)(end.Value.ToTimeSpan() - start.Value.ToTimeSpan()).TotalMinutes + (end.Value < start.Value ? 1440 : 0);
    private static string S(int value) => value.ToString(System.Globalization.CultureInfo.InvariantCulture);
    private static string Fmt(DateTimeOffset? value) => value?.ToString("yyyy-MM-dd HH:mm:ss zzz") ?? "";
    private static string Fmt(DateTimeOffset value) => value.ToString("yyyy-MM-dd HH:mm:ss zzz");
    private sealed record PageData(string Type, IReadOnlyList<string> Columns, IReadOnlyList<IReadOnlyList<string>> Rows, int Total);
}
