using AttendanceSystem.Application.Abstractions;
using AttendanceSystem.Application.Common;
using AttendanceSystem.Application.DTOs.Events;
using AttendanceSystem.Application.Services;
using AttendanceSystem.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AttendanceSystem.Infrastructure.Services;

public sealed class EventQueryService(AppDbContext db, IAuditService audit) : IEventQueryService
{
    public async Task<PagedResult<AuditLogDto>> AuditAsync(Guid? userId, string? action, DateTimeOffset? from, DateTimeOffset? to, int page, int pageSize, CancellationToken ct)
    {
        var query = db.AuditLogs.AsNoTracking();
        if (userId.HasValue) query = query.Where(x => x.UserId == userId.Value);
        if (!string.IsNullOrWhiteSpace(action)) query = query.Where(x => EF.Functions.ILike(x.Action, $"%{action.Trim()}%"));
        if (from.HasValue) query = query.Where(x => x.CreatedAt >= from.Value);
        if (to.HasValue) query = query.Where(x => x.CreatedAt <= to.Value);
        var total = await query.CountAsync(ct);
        var items = await query.OrderByDescending(x => x.CreatedAt).Skip((page - 1) * pageSize).Take(pageSize)
            .Select(x => new AuditLogDto(x.Id, x.UserId, x.Action, x.EntityType, x.EntityId, x.DetailsJson, x.IpAddress, x.CreatedAt))
            .ToListAsync(ct);
        return new PagedResult<AuditLogDto>(items, total, page, pageSize);
    }

    public async Task<PagedResult<DoorEventDto>> DoorEventsAsync(Guid? doorId, Guid? employeeId, string? result, DateTimeOffset? from, DateTimeOffset? to, int page, int pageSize, CancellationToken ct)
    {
        var query = db.DoorEvents.AsNoTracking();
        if (doorId.HasValue) query = query.Where(x => x.DoorId == doorId.Value);
        if (employeeId.HasValue) query = query.Where(x => x.EmployeeId == employeeId.Value);
        if (!string.IsNullOrWhiteSpace(result)) query = query.Where(x => EF.Functions.ILike(x.Result, result.Trim()));
        if (from.HasValue) query = query.Where(x => x.EventTime >= from.Value);
        if (to.HasValue) query = query.Where(x => x.EventTime <= to.Value);

        var total = await query.CountAsync(ct);
        var events = await query.OrderByDescending(x => x.EventTime).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        var names = await LoadNamesAsync(events, ct);
        var items = events.Select(x => new DoorEventDto(x.Id, x.EmployeeId, Name(names.Employees, x.EmployeeId),
            x.DoorId, Name(names.Doors, x.DoorId), x.DeviceId, Name(names.Devices, x.DeviceId), x.EventTime,
            x.Result, x.Reason, x.AcknowledgedAt, x.AcknowledgedBy)).ToList();
        return new PagedResult<DoorEventDto>(items, total, page, pageSize);
    }

    public async Task<PagedResult<AlarmDto>> AlarmsAsync(bool acknowledged, int page, int pageSize, CancellationToken ct)
    {
        var query = db.DoorEvents.AsNoTracking().Where(x => x.Result == "forced" || x.Result == "held_open" || x.Result == "emergency_unlock");
        query = acknowledged ? query.Where(x => x.AcknowledgedAt != null) : query.Where(x => x.AcknowledgedAt == null);
        var total = await query.CountAsync(ct);
        var events = await query.OrderByDescending(x => x.EventTime).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        var names = await LoadNamesAsync(events, ct);
        var items = events.Select(x => new AlarmDto(x.Id, x.DoorId, Name(names.Doors, x.DoorId), x.DeviceId,
            Name(names.Devices, x.DeviceId), x.EventTime, x.Result, x.Reason, x.AcknowledgedAt, x.AcknowledgedBy)).ToList();
        return new PagedResult<AlarmDto>(items, total, page, pageSize);
    }

    public async Task<bool> AcknowledgeAlarmAsync(Guid id, Guid? userId, CancellationToken ct)
    {
        var alarm = await db.DoorEvents.SingleOrDefaultAsync(x => x.Id == id
            && (x.Result == "forced" || x.Result == "held_open" || x.Result == "emergency_unlock"), ct);
        if (alarm is null) return false;
        if (alarm.AcknowledgedAt is not null) return true;
        alarm.AcknowledgedAt = DateTimeOffset.UtcNow;
        alarm.AcknowledgedBy = userId;
        await db.SaveChangesAsync(ct);
        await audit.LogAsync("door-event.alarm.acknowledge", "DoorEvent", alarm.Id, new { alarm.DoorId, alarm.Result }, ct);
        return true;
    }

    public async Task<bool> ResolveAlarmAsync(Guid id, Guid? userId, string notes, CancellationToken ct)
    {
        var alarm = await db.DoorEvents.SingleOrDefaultAsync(x => x.Id == id
            && (x.Result == "forced" || x.Result == "held_open" || x.Result == "emergency_unlock"), ct);
        if (alarm is null) return false;
        alarm.AcknowledgedAt ??= DateTimeOffset.UtcNow;
        alarm.AcknowledgedBy ??= userId;
        alarm.ResolutionNotes = notes.Length > 1000 ? notes[..1000] : notes;
        await db.SaveChangesAsync(ct);
        await audit.LogAsync("door-event.alarm.resolve", "DoorEvent", alarm.Id,
            new { alarm.DoorId, alarm.Result, alarm.ResolutionNotes }, ct);
        return true;
    }

    private static string? Name(Dictionary<Guid, string> map, Guid? id) => id is Guid value && map.TryGetValue(value, out var name) ? name : null;

    private async Task<(Dictionary<Guid, string> Employees, Dictionary<Guid, string> Doors, Dictionary<Guid, string> Devices)> LoadNamesAsync(
        List<AppDoorEvent> events, CancellationToken ct)
    {
        var employeeIds = events.Where(x => x.EmployeeId != null).Select(x => x.EmployeeId!.Value).Distinct().ToArray();
        var doorIds = events.Where(x => x.DoorId != null).Select(x => x.DoorId!.Value).Distinct().ToArray();
        var deviceIds = events.Where(x => x.DeviceId != null).Select(x => x.DeviceId!.Value).Distinct().ToArray();
        var employees = employeeIds.Length == 0 ? [] : await db.Employees.AsNoTracking().Where(x => employeeIds.Contains(x.Id))
            .Select(x => new { x.Id, x.FullName }).ToDictionaryAsync(x => x.Id, x => x.FullName, ct);
        var doors = doorIds.Length == 0 ? [] : await db.Doors.AsNoTracking().Where(x => doorIds.Contains(x.Id))
            .Select(x => new { x.Id, x.Name }).ToDictionaryAsync(x => x.Id, x => x.Name, ct);
        var devices = deviceIds.Length == 0 ? [] : await db.Devices.AsNoTracking().Where(x => deviceIds.Contains(x.Id))
            .Select(x => new { x.Id, x.Name }).ToDictionaryAsync(x => x.Id, x => x.Name, ct);
        return (employees, doors, devices);
    }
}
