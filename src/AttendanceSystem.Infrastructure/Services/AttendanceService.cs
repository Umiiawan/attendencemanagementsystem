using AttendanceSystem.Application.Abstractions;
using AttendanceSystem.Application.Common;
using AttendanceSystem.Application.DTOs.Attendance;
using AttendanceSystem.Application.Services;
using AttendanceSystem.Application.Time;
using AttendanceSystem.Infrastructure.Persistence;
using AttendanceSystem.Infrastructure.Time;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace AttendanceSystem.Infrastructure.Services;

public sealed class AttendanceService(AppDbContext db, IPunchProcessor processor, IAuditService audit, IInstallationTimeZone timeZone, ILogger<AttendanceService> logger) : IAttendanceService
{
    public async Task<PagedResult<AttendanceDailyDto>> GetDailyAsync(DateOnly date, Guid? departmentId, string? status, Guid? employeeId, int page, int pageSize, CancellationToken cancellationToken)
    {
        var query = DailyQuery(date, departmentId, employeeId, status);
        var total = await query.CountAsync(cancellationToken);
        var items = await query.Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(cancellationToken);
        var departments = await DepartmentNamesAsync(items.Select(x => x.DepartmentId), cancellationToken);
        var filled = items.Select(x => x.DepartmentId is Guid id && departments.TryGetValue(id, out var name)
            ? x with { Department = name } : x).ToList();
        return new PagedResult<AttendanceDailyDto>(filled, total, page, pageSize);
    }

    public async Task<AttendanceDashboardDto> GetDashboardAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        // Aggregate in PostgreSQL so the dashboard never depends on a single page of rows.
        var totals = await db.AttendanceSummaries.AsNoTracking()
            .Where(x => x.Date >= from && x.Date <= to)
            .GroupBy(x => x.Date)
            .Select(g => new
            {
                Date = g.Key,
                Total = g.Count(),
                Present = g.Count(x => x.Status == "present" || x.Status == "late" || x.Status == "half_day"),
                Late = g.Count(x => x.LateMinutes > 0),
                Absent = g.Count(x => x.Status == "absent"),
                Early = g.Count(x => x.EarlyOutMinutes > 0),
                Incomplete = g.Count(x => x.Status == "incomplete")
            })
            .ToListAsync(cancellationToken);
        // Return every day in the requested window so a sparse trend never collapses into a single bar.
        var byDate = totals.ToDictionary(x => x.Date);
        var days = new List<AttendanceDashboardDayDto>();
        for (var date = from; date <= to; date = date.AddDays(1))
            days.Add(byDate.TryGetValue(date, out var row)
                ? new AttendanceDashboardDayDto(date, row.Total, row.Present, row.Late, row.Absent, row.Early, row.Incomplete)
                : new AttendanceDashboardDayDto(date, 0, 0, 0, 0, 0, 0));

        var byDepartment = await (from s in db.AttendanceSummaries.AsNoTracking()
                                  join e in db.Employees.AsNoTracking() on s.EmployeeId equals e.Id
                                  where s.Date == to
                                  group s by e.DepartmentId into g
                                  select new
                                  {
                                      DepartmentId = g.Key,
                                      Total = g.Count(),
                                      Present = g.Count(x => x.Status == "present" || x.Status == "late" || x.Status == "half_day")
                                  }).ToListAsync(cancellationToken);
        var names = await DepartmentNamesAsync(byDepartment.Select(x => x.DepartmentId), cancellationToken);
        var departments = byDepartment
            .Select(x => new AttendanceDepartmentSummaryDto(x.DepartmentId,
                x.DepartmentId is Guid id && names.TryGetValue(id, out var name) ? name : "Unassigned", x.Total, x.Present))
            .OrderByDescending(x => x.Total).ThenBy(x => x.Department).ToList();

        return new AttendanceDashboardDto(days, departments);
    }

    public async Task<AttendanceSummaryDetailDto?> GetSummaryAsync(Guid employeeId, DateOnly date, CancellationToken cancellationToken)
    {
        var daily = await GetDailyAsync(date, null, null, employeeId, 1, 1, cancellationToken);
        var summary = daily.Items.FirstOrDefault();
        if (summary is null) return null;
        var pairs = await (from s in db.AttendanceSummaries join p in db.AttendancePunchPairs on s.Id equals p.SummaryId
            where s.EmployeeId == employeeId && s.Date == date orderby p.PairIndex
            select new PunchPairDto(p.PairIndex, p.InTime, p.OutTime, p.DurationMinutes, p.IsBreak)).ToListAsync(cancellationToken);
        return new(summary, pairs);
    }

    private IQueryable<AttendanceDailyDto> DailyQuery(DateOnly date, Guid? departmentId, Guid? employeeId, string? status)
    {
        var joined = from s in db.AttendanceSummaries.AsNoTracking()
                     join e in db.Employees.AsNoTracking() on s.EmployeeId equals e.Id
                     where s.Date == date
                     select new { s, e };
        if (departmentId.HasValue) joined = joined.Where(x => x.e.DepartmentId == departmentId.Value);
        if (employeeId.HasValue) joined = joined.Where(x => x.e.Id == employeeId.Value);
        if (!string.IsNullOrWhiteSpace(status)) joined = joined.Where(x => EF.Functions.ILike(x.s.Status, status.Trim()));
        return joined.OrderBy(x => x.e.FullName).ThenBy(x => x.e.EmpCode)
            .Select(x => new AttendanceDailyDto(
                x.s.Id, x.e.Id, x.e.EmpCode, x.e.FullName, x.e.DepartmentId, null,
                x.s.Date, x.s.FirstIn, x.s.LastOut, x.s.TotalWorkMinutes, x.s.TotalBreakMinutes,
                x.s.LateMinutes, x.s.EarlyOutMinutes, x.s.OvertimeMinutes, x.s.Status,
                x.e.PhotoStorageKey != null ? $"/api/v1/employees/{x.e.Id}/photo/{x.e.PhotoStorageKey}" : null,
                x.e.PhotoStorageKey != null,
                x.e.PhotoContentType));
    }

    private async Task<Dictionary<Guid, string>> DepartmentNamesAsync(IEnumerable<Guid?> ids, CancellationToken cancellationToken)
    {
        var keys = ids.Where(x => x.HasValue).Select(x => x!.Value).Distinct().ToArray();
        return keys.Length == 0
            ? []
            : await db.Departments.AsNoTracking().Where(x => keys.Contains(x.Id))
                .ToDictionaryAsync(x => x.Id, x => x.Name, cancellationToken);
    }

    public async Task<PagedResult<AttendanceLogDto>> GetLogsAsync(DateOnly? date, Guid? departmentId, string? status, Guid? employeeId, Guid? deviceId, int page, int pageSize, CancellationToken cancellationToken, Guid? logId = null)
    {
        var query = db.AttendanceLogs.AsNoTracking().AsQueryable();
        if (logId.HasValue) query = query.Where(x => x.Id == logId.Value);
        if (date.HasValue) { var (from, to) = TimeZoneResolver.LocalDayWindow(await timeZone.GetAsync(cancellationToken), date.Value); query = query.Where(x => x.PunchTime >= from && x.PunchTime < to); }
        if (employeeId.HasValue) query = query.Where(x => x.EmployeeId == employeeId);
        if (deviceId.HasValue) query = query.Where(x => x.DeviceId == deviceId);
        if (departmentId.HasValue) query = query.Where(x => x.Employee != null && x.Employee.DepartmentId == departmentId);
        if (!string.IsNullOrWhiteSpace(status)) query = query.Where(x => x.Employee != null && EF.Functions.ILike(x.Employee.Status, status.Trim()));
        var total = await query.CountAsync(cancellationToken);
        var items = await query.OrderByDescending(x => x.PunchTime).Skip((page - 1) * pageSize).Take(pageSize)
            .Select(x => new AttendanceLogDto(x.Id, x.EmployeeId, x.Employee == null ? null : x.Employee.EmpCode, x.Employee == null ? null : x.Employee.FullName, x.DeviceId, x.DoorId, x.PunchTime, x.VerificationType, x.Direction, x.IsProcessed)).ToListAsync(cancellationToken);

        var employeeIds = items.Where(x => x.EmployeeId.HasValue).Select(x => x.EmployeeId!.Value).Distinct().ToArray();
        var deviceIds = items.Where(x => x.DeviceId.HasValue).Select(x => x.DeviceId!.Value).Distinct().ToArray();
        var employees = new Dictionary<Guid, LogEmployeeInfo>();
        if (employeeIds.Length > 0)
        {
            employees = await db.Employees.AsNoTracking().Where(e => employeeIds.Contains(e.Id))
                .Select(e => new LogEmployeeInfo(e.Id, e.Department != null ? e.Department.Name : null, e.PhotoStorageKey, e.PhotoContentType))
                .ToDictionaryAsync(e => e.Id, cancellationToken);
        }
        var deviceNames = new Dictionary<Guid, string>();
        if (deviceIds.Length > 0)
        {
            deviceNames = await db.Devices.AsNoTracking().Where(d => deviceIds.Contains(d.Id))
                .Select(d => new { d.Id, d.Name })
                .ToDictionaryAsync(d => d.Id, d => d.Name, cancellationToken);
        }
        var statuses = new Dictionary<Guid, string>();
        if (date.HasValue && employeeIds.Length > 0)
        {
            statuses = await db.AttendanceSummaries.AsNoTracking()
                .Where(s => s.Date == date.Value && employeeIds.Contains(s.EmployeeId))
                .Select(s => new { s.EmployeeId, s.Status })
                .ToDictionaryAsync(s => s.EmployeeId, s => s.Status, cancellationToken);
        }
        var logIds = items.Select(x => x.Id).ToArray();
        var snapshots = await db.AttendanceSnapshots.AsNoTracking().Where(x => logIds.Contains(x.AttendanceLogId) && x.StorageKey != "" && x.SourceUrl == null)
            .ToDictionaryAsync(x => x.AttendanceLogId, x => x.Id, cancellationToken);
        var enriched = items.Select(log =>
        {
            employees.TryGetValue(log.EmployeeId ?? Guid.Empty, out var employee);
            deviceNames.TryGetValue(log.DeviceId ?? Guid.Empty, out var deviceName);
            statuses.TryGetValue(log.EmployeeId ?? Guid.Empty, out var attendanceStatus);
            return log with
            {
                SnapshotUrl = snapshots.TryGetValue(log.Id, out var snapshotId) ? $"/api/v1/image-privacy/snapshots/{snapshotId}" : null,
                DepartmentName = employee?.DepartmentName,
                DeviceName = deviceName,
                EmployeePhotoUrl = employee?.PhotoStorageKey is { Length: > 0 } key ? $"/api/v1/employees/{employee.Id}/photo/{key}" : null,
                EmployeeHasPhoto = employee?.PhotoStorageKey is { Length: > 0 },
                EmployeePhotoContentType = employee?.PhotoContentType,
                AttendanceStatus = attendanceStatus
            };
        }).ToList();
        return new(enriched, total, page, pageSize);
    }

    private sealed record LogEmployeeInfo(Guid Id, string? DepartmentName, string? PhotoStorageKey, string? PhotoContentType);
    public async Task<int> RecomputeAsync(DateOnly from, DateOnly to, Guid? employeeId, CancellationToken cancellationToken)
    {
        if (to < from) throw new ArgumentOutOfRangeException(nameof(to), "To must be on or after From.");
        if (to.DayNumber - from.DayNumber > 366) throw new ArgumentOutOfRangeException(nameof(to), "A recompute range cannot exceed 367 calendar days.");
        await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, cancellationToken);
        var processed = await processor.ProcessRangeAsync(from, to, employeeId, cancellationToken);
        await audit.LogAsync("attendance.recompute", "AttendanceSummary", employeeId, new { From = from, To = to, EmployeeId = employeeId, processed }, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        logger.LogInformation("Attendance recomputed for {From} through {To}, employee {EmployeeId}; {Count} summaries", from, to, employeeId, processed);
        return processed;
    }
    public async Task<AttendanceMonthlyDto> GetMonthlyAsync(int year, int month, Guid? departmentId, Guid? employeeId, CancellationToken cancellationToken)
    {
        if (month is < 1 or > 12) throw new ArgumentOutOfRangeException(nameof(month), "Month must be between 1 and 12.");
        if (year is < 2000 or > 2200) throw new ArgumentOutOfRangeException(nameof(year), "Year is out of range.");
        var rangeStart = new DateOnly(year, month, 1);
        var rangeEnd = rangeStart.AddMonths(1).AddDays(-1);
        var joined = from s in db.AttendanceSummaries.AsNoTracking()
                     join e in db.Employees.AsNoTracking() on s.EmployeeId equals e.Id
                     where s.Date >= rangeStart && s.Date <= rangeEnd
                     select new { s, e };
        if (departmentId.HasValue) joined = joined.Where(x => x.e.DepartmentId == departmentId.Value);
        if (employeeId.HasValue) joined = joined.Where(x => x.e.Id == employeeId.Value);
        var raw = await joined.Select(x => new MonthlyRow(x.e.Id, x.e.EmpCode, x.e.FullName, x.e.DepartmentId, x.s.Date,
                x.s.Status, x.s.TotalWorkMinutes, x.s.TotalBreakMinutes, x.s.LateMinutes, x.s.EarlyOutMinutes, x.s.OvertimeMinutes))
            .ToListAsync(cancellationToken);

        var departments = await DepartmentNamesAsync(raw.Select(x => x.DepartmentId), cancellationToken);
        var rows = raw.GroupBy(x => new { x.EmployeeId, x.EmpCode, x.FullName, x.DepartmentId })
            .Select(g => new AttendanceMonthlyRowDto(g.Key.EmployeeId, g.Key.EmpCode, g.Key.FullName, g.Key.DepartmentId,
                g.Key.DepartmentId is Guid id && departments.TryGetValue(id, out var name) ? name : null,
                g.Count(),
                g.Count(x => x.Status is AttendanceStatus.Present or AttendanceStatus.Late or AttendanceStatus.HalfDay),
                g.Count(x => x.Status == AttendanceStatus.Absent),
                g.Count(x => x.LateMinutes > 0),
                g.Count(x => x.Status == AttendanceStatus.Incomplete),
                g.Count(x => x.Status == AttendanceStatus.HalfDay),
                g.Count(x => x.Status == AttendanceStatus.Holiday),
                g.Sum(x => x.WorkMinutes), g.Sum(x => x.BreakMinutes),
                g.Sum(x => x.LateMinutes), g.Sum(x => x.EarlyOutMinutes), g.Sum(x => x.OvertimeMinutes)))
            .OrderBy(x => x.EmployeeName).ThenBy(x => x.EmployeeCode).ToList();
        return new AttendanceMonthlyDto(year, month, rows, rows.Count);
    }

    public async Task<AttendanceCalendarDto?> GetCalendarAsync(Guid employeeId, int year, int month, CancellationToken cancellationToken)
    {
        if (month is < 1 or > 12) return null;
        var employee = await db.Employees.AsNoTracking().Where(x => x.Id == employeeId)
            .Select(x => new { x.Id, x.EmpCode, x.FullName }).SingleOrDefaultAsync(cancellationToken);
        if (employee is null) return null;
        var rangeStart = new DateOnly(year, month, 1);
        var rangeEnd = rangeStart.AddMonths(1).AddDays(-1);
        var days = await db.AttendanceSummaries.AsNoTracking()
            .Where(x => x.EmployeeId == employeeId && x.Date >= rangeStart && x.Date <= rangeEnd)
            .OrderBy(x => x.Date)
            .Select(x => new AttendanceDayDto(x.Date, x.Status, x.FirstIn, x.LastOut, x.TotalWorkMinutes,
                x.TotalBreakMinutes, x.LateMinutes, x.EarlyOutMinutes, x.OvertimeMinutes))
            .ToListAsync(cancellationToken);
        return new AttendanceCalendarDto(employee.Id, employee.FullName, employee.EmpCode, year, month, days);
    }

    public async Task<PagedResult<QuarantinedEventDto>> GetQuarantinedAsync(int page, int pageSize, CancellationToken cancellationToken)
    {
        var query = db.UnmatchedDeviceEvents.AsNoTracking().Where(x => x.ResolvedAt == null);
        var total = await query.CountAsync(cancellationToken);
        var items = await query.OrderByDescending(x => x.ReceivedAt).Skip((page - 1) * pageSize).Take(pageSize)
            .Select(x => new QuarantinedEventDto(x.Id, x.DeviceId, x.EmployeeCode, x.PunchTime, x.VerificationType, x.Direction, x.ReceivedAt, x.ResolvedAt))
            .ToListAsync(cancellationToken);
        return new(items, total, page, pageSize);
    }

    public async Task<AttendanceSystem.Application.Common.Result<QuarantineMapResult>> MapQuarantinedAsync(Guid eventId, Guid employeeId, CancellationToken cancellationToken)
    {
        var evt = await db.UnmatchedDeviceEvents.AsNoTracking().SingleOrDefaultAsync(x => x.Id == eventId, cancellationToken);
        if (evt is null) return AttendanceSystem.Application.Common.Result<QuarantineMapResult>.Fail("Quarantined event was not found.", "NOT_FOUND");
        if (evt.ResolvedAt is not null && evt.ResolvedEmployeeId != employeeId)
            return AttendanceSystem.Application.Common.Result<QuarantineMapResult>.Fail("Event is already mapped to another employee.", "ALREADY_MAPPED");
        if (!await db.Employees.AnyAsync(x => x.Id == employeeId && x.Status == "active", cancellationToken))
            return AttendanceSystem.Application.Common.Result<QuarantineMapResult>.Fail("Employee was not found or is inactive.", "NOT_FOUND_EMPLOYEE");
        var wasResolved = evt.ResolvedAt is not null;
        var mapped = await processor.MapQuarantinedEventAsync(eventId, employeeId, cancellationToken);
        if (!mapped) return AttendanceSystem.Application.Common.Result<QuarantineMapResult>.Fail("The event could not be mapped.", "MAP_FAILED");
        await audit.LogAsync("attendance.quarantine.map", "UnmatchedDeviceEvent", eventId, new { employeeId, evt.EmployeeCode, evt.DeviceId, evt.PunchTime }, cancellationToken);
        return AttendanceSystem.Application.Common.Result<QuarantineMapResult>.Ok(new QuarantineMapResult(true, wasResolved, eventId, employeeId,
            wasResolved ? "Event was already mapped; no duplicate attendance was created." : "Event mapped and attendance recalculated."));
    }

    public async Task<int> ReprocessQuarantinedAsync(CancellationToken cancellationToken)
    {
        var resolved = await processor.ReprocessQuarantinedAsync(cancellationToken);
        if (resolved > 0)
            await audit.LogAsync("attendance.quarantine.reprocess", "UnmatchedDeviceEvent", null, new { resolved }, cancellationToken);
        return resolved;
    }


    private static async Task<PagedResult<AttendanceDailyDto>> PageAsync(IQueryable<AttendanceDailyDto> query, int page, int pageSize, CancellationToken cancellationToken)
    {
        var total = await query.CountAsync(cancellationToken);
        var items = await query.OrderBy(x => x.EmployeeName).ThenBy(x => x.EmployeeCode).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(cancellationToken);
        return new(items, total, page, pageSize);
    }
    private sealed record DailyRow(Guid Id, Guid EmployeeId, string EmpCode, string FullName, Guid? DepartmentId,
        DateOnly Date, DateTimeOffset? FirstIn, DateTimeOffset? LastOut, int TotalWorkMinutes, int TotalBreakMinutes,
        int LateMinutes, int EarlyOutMinutes, int OvertimeMinutes, string Status);

    private sealed record MonthlyRow(Guid EmployeeId, string EmpCode, string FullName, Guid? DepartmentId, DateOnly Date,
        string Status, int WorkMinutes, int BreakMinutes, int LateMinutes, int EarlyOutMinutes, int OvertimeMinutes);
}
