using AttendanceSystem.Application.Abstractions;
using AttendanceSystem.Application.Common;
using AttendanceSystem.Application.DTOs.MasterData;
using AttendanceSystem.Application.Services;
using AttendanceSystem.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace AttendanceSystem.Infrastructure.Services;

public sealed class DepartmentService(AppDbContext db, IAuditService audit, ILogger<DepartmentService> logger) : IDepartmentService
{
    public async Task<PagedResult<DepartmentDto>> ListAsync(int page, int pageSize, string? search, bool? active, CancellationToken cancellationToken)
    {
        var query = db.Departments.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = $"%{search.Trim()}%";
            query = query.Where(x => EF.Functions.ILike(x.Name, pattern));
        }
        if (active.HasValue) query = query.Where(x => x.IsActive == active.Value);

        var total = await query.CountAsync(cancellationToken);
        var items = await query.OrderBy(x => x.Name).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(cancellationToken);
        var ids = items.Select(x => x.Id).ToArray();
        var counts = await db.Employees.AsNoTracking()
            .Where(x => x.DepartmentId != null && ids.Contains(x.DepartmentId!.Value))
            .GroupBy(x => x.DepartmentId!.Value)
            .Select(g => new { DepartmentId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.DepartmentId, x => x.Count, cancellationToken);

        return new PagedResult<DepartmentDto>(
            items.Select(x => new DepartmentDto(x.Id, x.Name, x.IsActive, x.DefaultPunchPolicyId, counts.GetValueOrDefault(x.Id))).ToList(),
            total, page, pageSize);
    }

    public async Task<DepartmentDto?> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        var item = await db.Departments.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (item is null) return null;
        var count = await db.Employees.CountAsync(x => x.DepartmentId == id, cancellationToken);
        return new DepartmentDto(item.Id, item.Name, item.IsActive, item.DefaultPunchPolicyId, count);
    }

    public async Task<Result<DepartmentDto>> CreateAsync(SaveDepartmentRequest request, CancellationToken cancellationToken)
    {
        var name = request.Name.Trim();
        if (await db.Departments.AnyAsync(x => x.Name.ToLower() == name.ToLower(), cancellationToken))
            return Result<DepartmentDto>.Fail("Department name already exists.", "DUPLICATE");
        if (request.DefaultPunchPolicyId is Guid policyId && !await db.PunchPolicies.AnyAsync(x => x.Id == policyId, cancellationToken))
            return Result<DepartmentDto>.Fail("Punch policy was not found.", "NOT_FOUND_POLICY");

        var item = new AppDepartment { Id = Guid.NewGuid(), Name = name, IsActive = request.IsActive, DefaultPunchPolicyId = request.DefaultPunchPolicyId };
        db.Departments.Add(item);
        await db.SaveChangesAsync(cancellationToken);
        await Audit("department.create", item.Id, new { item.Name, item.IsActive, item.DefaultPunchPolicyId }, cancellationToken);
        return Result<DepartmentDto>.Ok(new DepartmentDto(item.Id, item.Name, item.IsActive, item.DefaultPunchPolicyId, 0));
    }

    public async Task<Result<DepartmentDto>> UpdateAsync(Guid id, SaveDepartmentRequest request, CancellationToken cancellationToken)
    {
        var item = await db.Departments.SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (item is null) return Result<DepartmentDto>.Fail("Department was not found.", "NOT_FOUND");
        var name = request.Name.Trim();
        if (await db.Departments.AnyAsync(x => x.Id != id && x.Name.ToLower() == name.ToLower(), cancellationToken))
            return Result<DepartmentDto>.Fail("Department name already exists.", "DUPLICATE");
        if (request.DefaultPunchPolicyId is Guid policyId && !await db.PunchPolicies.AnyAsync(x => x.Id == policyId, cancellationToken))
            return Result<DepartmentDto>.Fail("Punch policy was not found.", "NOT_FOUND_POLICY");

        item.Name = name;
        item.IsActive = request.IsActive;
        item.DefaultPunchPolicyId = request.DefaultPunchPolicyId;
        await db.SaveChangesAsync(cancellationToken);
        await Audit("department.update", item.Id, new { item.Name, item.IsActive, item.DefaultPunchPolicyId }, cancellationToken);
        return Result<DepartmentDto>.Ok((await GetAsync(id, cancellationToken))!);
    }

    public async Task<Result<DepartmentDto>> SetActiveAsync(Guid id, bool active, CancellationToken cancellationToken)
    {
        var item = await db.Departments.SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (item is null) return Result<DepartmentDto>.Fail("Department was not found.", "NOT_FOUND");
        item.IsActive = active;
        await db.SaveChangesAsync(cancellationToken);
        await Audit(active ? "department.activate" : "department.deactivate", item.Id, new { item.Name }, cancellationToken);
        return Result<DepartmentDto>.Ok((await GetAsync(id, cancellationToken))!);
    }

    public async Task<Result> DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        var item = await db.Departments.SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (item is null) return Result.Fail("Department was not found.", "NOT_FOUND");
        if (await db.Employees.AnyAsync(x => x.DepartmentId == id, cancellationToken))
            return Result.Fail("Department still has employees. Reassign them or deactivate the department instead.", "IN_USE");
        db.Departments.Remove(item);
        await db.SaveChangesAsync(cancellationToken);
        await Audit("department.delete", id, new { item.Name }, cancellationToken);
        return Result.Ok();
    }

    private async Task Audit(string action, Guid id, object detail, CancellationToken cancellationToken)
    {
        try { await audit.LogAsync(action, "Department", id, detail, cancellationToken); }
        catch (Exception exception) when (exception is not OperationCanceledException) { logger.LogWarning(exception, "Unable to write audit event {Action}", action); }
    }
}
