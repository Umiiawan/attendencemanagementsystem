using AttendanceSystem.Application.Abstractions;
using AttendanceSystem.Application.Common;
using AttendanceSystem.Application.DTOs.MasterData;
using AttendanceSystem.Application.Services;
using AttendanceSystem.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace AttendanceSystem.Infrastructure.Services;

public sealed class ShiftService(AppDbContext db, IAuditService audit, ILogger<ShiftService> logger) : IShiftService
{
    public async Task<IReadOnlyList<ShiftDto>> ListAsync(bool? active, CancellationToken cancellationToken)
    {
        var query = db.Shifts.AsNoTracking();
        if (active.HasValue) query = query.Where(x => x.IsActive == active.Value);
        var items = await query.OrderBy(x => x.Name).ToListAsync(cancellationToken);
        var counts = await EmployeeCountsAsync(cancellationToken);
        return items.Select(x => ToDto(x, counts.GetValueOrDefault(x.Id))).ToList();
    }

    public async Task<ShiftDto?> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        var item = await db.Shifts.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
        return item is null ? null : ToDto(item, (await EmployeeCountsAsync(cancellationToken)).GetValueOrDefault(id));
    }

    public async Task<Result<ShiftDto>> CreateAsync(SaveShiftRequest request, CancellationToken cancellationToken)
    {
        var validation = await ValidateAsync(request, null, cancellationToken);
        if (validation is not null) return Result<ShiftDto>.Fail(validation.Value.Message, validation.Value.Code);

        var item = new AppShift { Id = Guid.NewGuid(), Name = request.Name.Trim() };
        Apply(item, request);
        db.Shifts.Add(item);
        await db.SaveChangesAsync(cancellationToken);
        await Audit("shift.create", item.Id, new { item.Name, item.StartTime, item.EndTime, item.WorkingDays }, cancellationToken);
        return Result<ShiftDto>.Ok(ToDto(item, 0));
    }

    public async Task<Result<ShiftDto>> UpdateAsync(Guid id, SaveShiftRequest request, CancellationToken cancellationToken)
    {
        var item = await db.Shifts.SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (item is null) return Result<ShiftDto>.Fail("Shift was not found.", "NOT_FOUND");
        var validation = await ValidateAsync(request, id, cancellationToken);
        if (validation is not null) return Result<ShiftDto>.Fail(validation.Value.Message, validation.Value.Code);

        Apply(item, request);
        await db.SaveChangesAsync(cancellationToken);
        await Audit("shift.update", item.Id, new { item.Name, item.StartTime, item.EndTime, item.WorkingDays }, cancellationToken);
        var count = await db.Employees.CountAsync(x => x.ShiftId == id, cancellationToken);
        return Result<ShiftDto>.Ok(ToDto(item, count));
    }

    public async Task<Result> DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        var item = await db.Shifts.SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (item is null) return Result.Fail("Shift was not found.", "NOT_FOUND");
        if (await db.Employees.AnyAsync(x => x.ShiftId == id, cancellationToken))
            return Result.Fail("Shift is assigned to employees and cannot be deleted.", "IN_USE");
        db.Shifts.Remove(item);
        await db.SaveChangesAsync(cancellationToken);
        await Audit("shift.delete", id, new { item.Name }, cancellationToken);
        return Result.Ok();
    }

    // Normalizes and validates configured working days (empty = every day).
    public static List<int> ParseWorkingDays(string? value, out bool valid)
    {
        valid = true;
        var days = new List<int>();
        if (string.IsNullOrWhiteSpace(value)) return days;
        foreach (var part in value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!int.TryParse(part, out var day) || day is < 0 or > 6) { valid = false; return days; }
            if (!days.Contains(day)) days.Add(day);
        }
        valid = true;
        return days;
    }

    private async Task<(string Message, string Code)?> ValidateAsync(SaveShiftRequest request, Guid? existingId, CancellationToken cancellationToken)
    {
        var name = request.Name.Trim();
        if (await db.Shifts.AnyAsync(x => x.Id != existingId && x.Name.ToLower() == name.ToLower(), cancellationToken))
            return ("Shift name already exists.", "DUPLICATE");
        if (request.StartTime == request.EndTime)
            return ("Shift start and end time must differ. A shift may cross midnight but cannot have a zero length.", "INVALID_TIMES");
        _ = ParseWorkingDays(request.WorkingDays, out var validDays);
        if (!validDays)
            return ("Working days must be comma separated day numbers from 0 (Sunday) to 6 (Saturday).", "INVALID_WORKING_DAYS");
        if (request.HolidayCalendarId is Guid calendarId && !await db.HolidayCalendars.AnyAsync(x => x.Id == calendarId, cancellationToken))
            return ("Holiday calendar was not found.", "NOT_FOUND_CALENDAR");
        return null;
    }

    private static void Apply(AppShift item, SaveShiftRequest request)
    {
        item.Name = request.Name.Trim();
        item.StartTime = request.StartTime;
        item.EndTime = request.EndTime;
        item.GraceMinutes = request.GraceMinutes;
        item.WorkingDays = string.IsNullOrWhiteSpace(request.WorkingDays)
            ? null
            : string.Join(',', ParseWorkingDays(request.WorkingDays, out _));
        item.HolidayCalendarId = request.HolidayCalendarId;
        item.BreakMinutes = request.BreakMinutes;
        item.HalfDayThresholdMinutes = request.HalfDayThresholdMinutes;
        item.IsActive = request.IsActive;
    }

    private static ShiftDto ToDto(AppShift x, int employeeCount) => new(
        x.Id, x.Name, x.StartTime, x.EndTime, x.GraceMinutes, x.WorkingDays, x.HolidayCalendarId,
        x.BreakMinutes, x.HalfDayThresholdMinutes, x.IsActive, x.EndTime <= x.StartTime, employeeCount);

    private async Task<Dictionary<Guid, int>> EmployeeCountsAsync(CancellationToken cancellationToken)
        => await db.Employees.AsNoTracking()
            .Where(x => x.ShiftId != null)
            .GroupBy(x => x.ShiftId!.Value)
            .Select(g => new { ShiftId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.ShiftId, x => x.Count, cancellationToken);

    private async Task Audit(string action, Guid id, object detail, CancellationToken cancellationToken)
    {
        try { await audit.LogAsync(action, "Shift", id, detail, cancellationToken); }
        catch (Exception exception) when (exception is not OperationCanceledException) { logger.LogWarning(exception, "Unable to write audit event {Action}", action); }
    }
}
