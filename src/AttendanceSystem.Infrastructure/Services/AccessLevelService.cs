using AttendanceSystem.Application.Abstractions;
using AttendanceSystem.Application.Common;
using AttendanceSystem.Application.DTOs.AccessLevels;
using AttendanceSystem.Application.Services;
using AttendanceSystem.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace AttendanceSystem.Infrastructure.Services;

public sealed class AccessLevelService(AppDbContext db, IAuditService audit, ILogger<AccessLevelService> logger) : IAccessLevelService
{
    public async Task<IReadOnlyList<AccessLevelDto>> ListAsync(CancellationToken ct)
    {
        var levels = await db.AccessLevels.AsNoTracking().OrderBy(x => x.Name).ToListAsync(ct);
        var ids = levels.Select(x => x.Id).ToArray();
        var links = await db.AccessLevelDoors.AsNoTracking().Where(x => ids.Contains(x.AccessLevelId)).ToListAsync(ct);
        return levels.Select(x => new AccessLevelDto(x.Id, x.Name, x.TimeZoneId, links.Where(y => y.AccessLevelId == x.Id).Select(y => y.DoorId).ToArray())).ToArray();
    }
    public async Task<AccessLevelDto?> GetAsync(Guid id, CancellationToken ct)
    {
        var item = await db.AccessLevels.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct);
        if (item is null) return null;
        var doors = await db.AccessLevelDoors.AsNoTracking().Where(x => x.AccessLevelId == id).Select(x => x.DoorId).ToListAsync(ct);
        return new(item.Id, item.Name, item.TimeZoneId, doors);
    }
    public async Task<Result<AccessLevelDto>> CreateAsync(SaveAccessLevelRequest request, CancellationToken ct)
    {
        var name = request.Name.Trim();
        if (await db.AccessLevels.AnyAsync(x => x.Name.ToLower() == name.ToLower(), ct)) return Result<AccessLevelDto>.Fail("Access level name already exists.", "DUPLICATE");
        if (request.TimeZoneId is Guid zoneId && !await db.TimeZones.AnyAsync(x => x.Id == zoneId, ct))
            return Result<AccessLevelDto>.Fail("Access time zone was not found.", "NOT_FOUND_TIMEZONE");
        var item = new AppAccessLevel { Id = Guid.NewGuid(), Name = name, TimeZoneId = request.TimeZoneId }; db.AccessLevels.Add(item); await db.SaveChangesAsync(ct);
        await Audit("access-level.create", item.Id, new { item.Name, item.TimeZoneId }, ct); return Result<AccessLevelDto>.Ok(new(item.Id, item.Name, item.TimeZoneId, []));
    }
    public async Task<Result<AccessLevelDto>> UpdateAsync(Guid id, SaveAccessLevelRequest request, CancellationToken ct)
    {
        var item = await db.AccessLevels.SingleOrDefaultAsync(x => x.Id == id, ct);
        if (item is null) return Result<AccessLevelDto>.Fail("Access level was not found.", "NOT_FOUND");
        var name = request.Name.Trim();
        if (await db.AccessLevels.AnyAsync(x => x.Id != id && x.Name.ToLower() == name.ToLower(), ct)) return Result<AccessLevelDto>.Fail("Access level name already exists.", "DUPLICATE");
        if (request.TimeZoneId is Guid zoneId && !await db.TimeZones.AnyAsync(x => x.Id == zoneId, ct))
            return Result<AccessLevelDto>.Fail("Access time zone was not found.", "NOT_FOUND_TIMEZONE");
        item.Name = name; item.TimeZoneId = request.TimeZoneId; await db.SaveChangesAsync(ct); await Audit("access-level.update", id, new { item.Name, item.TimeZoneId }, ct);
        return Result<AccessLevelDto>.Ok((await GetAsync(id, ct))!);
    }
    public async Task<Result> DeleteAsync(Guid id, CancellationToken ct)
    {
        var item = await db.AccessLevels.SingleOrDefaultAsync(x => x.Id == id, ct);
        if (item is null) return Result.Fail("Access level was not found.", "NOT_FOUND");
        if (await db.Employees.AnyAsync(x => x.AccessLevelId == id, ct)) return Result.Fail("Access level is assigned to employees and cannot be deleted.", "IN_USE");
        db.AccessLevels.Remove(item);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (ex.GetBaseException() is PostgresException { SqlState: PostgresErrorCodes.ForeignKeyViolation }) { return Result.Fail("Access level is in use and cannot be deleted.", "IN_USE"); }
        await Audit("access-level.delete", id, new { item.Name }, ct); return Result.Ok();
    }
    public async Task<Result<AccessLevelDto>> AddDoorAsync(Guid id, Guid doorId, CancellationToken ct)
    {
        if (!await db.AccessLevels.AnyAsync(x => x.Id == id, ct)) return Result<AccessLevelDto>.Fail("Access level was not found.", "NOT_FOUND");
        if (!await db.Doors.AnyAsync(x => x.Id == doorId, ct)) return Result<AccessLevelDto>.Fail("Door was not found.", "NOT_FOUND_DOOR");
        if (await db.AccessLevelDoors.AnyAsync(x => x.AccessLevelId == id && x.DoorId == doorId, ct)) return Result<AccessLevelDto>.Fail("Door is already assigned to this access level.", "DUPLICATE");
        db.AccessLevelDoors.Add(new AppAccessLevelDoor { AccessLevelId = id, DoorId = doorId }); await db.SaveChangesAsync(ct);
        await Audit("access-level.door.add", id, new { DoorId = doorId }, ct); return Result<AccessLevelDto>.Ok((await GetAsync(id, ct))!);
    }
    public async Task<Result> RemoveDoorAsync(Guid id, Guid doorId, CancellationToken ct)
    {
        if (!await db.AccessLevels.AnyAsync(x => x.Id == id, ct)) return Result.Fail("Access level was not found.", "NOT_FOUND");
        var link = await db.AccessLevelDoors.SingleOrDefaultAsync(x => x.AccessLevelId == id && x.DoorId == doorId, ct);
        if (link is null) return Result.Fail("Door is not assigned to this access level.", "NOT_FOUND_LINK");
        db.AccessLevelDoors.Remove(link); await db.SaveChangesAsync(ct); await Audit("access-level.door.remove", id, new { DoorId = doorId }, ct); return Result.Ok();
    }
    public async Task<Result<int>> ApplyAsync(Guid id, ApplyAccessLevelRequest request, CancellationToken ct)
    {
        if (!await db.AccessLevels.AnyAsync(x => x.Id == id, ct)) return Result<int>.Fail("Access level was not found.", "NOT_FOUND");
        var requested = request.EmployeeIds.Distinct().ToArray();
        var employees = await db.Employees.Where(x => requested.Contains(x.Id)).ToListAsync(ct);
        if (employees.Count != requested.Length) return Result<int>.Fail("One or more employees were not found.", "NOT_FOUND_EMPLOYEE");
        foreach (var employee in employees) employee.AccessLevelId = id;
        await db.SaveChangesAsync(ct); await Audit("access-level.apply", id, new { EmployeeIds = requested, Count = employees.Count }, ct);
        return Result<int>.Ok(employees.Count);
    }
    private async Task Audit(string action, Guid id, object detail, CancellationToken ct)
    {
        try { await audit.LogAsync(action, "AccessLevel", id, detail, ct); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) { logger.LogError(ex, "Unable to write audit event {Action} for access level {Id}", action, id); }
    }
}
