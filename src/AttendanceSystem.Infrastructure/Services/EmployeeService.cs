using AttendanceSystem.Application.Abstractions;
using AttendanceSystem.Application.Common;
using AttendanceSystem.Application.DTOs.Employees;
using AttendanceSystem.Application.Services;
using AttendanceSystem.Application.Settings;
using AttendanceSystem.DAL;
using AttendanceSystem.Infrastructure.Persistence;
using AttendanceSystem.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;
using System.Text.Json;
using IEmployeePhotoStorage = AttendanceSystem.Application.Abstractions.IEmployeePhotoStorage;

namespace AttendanceSystem.Infrastructure.Services;

public sealed class EmployeeService : IEmployeeService
{
    private readonly AppDbContext _dbContext;
    private readonly IAuditService _auditService;
    private readonly IDeviceDriverFactory _driverFactory;
    private readonly ISystemSettingsService _settings;
    private readonly DeviceCredentialResolver _credentials;
    private readonly ILogger<EmployeeService> _logger;
    private readonly IEmployeePhotoStorage _photoStorage;

    public EmployeeService(
        AppDbContext dbContext,
        IAuditService auditService,
        IDeviceDriverFactory driverFactory,
        ISystemSettingsService settings,
        DeviceCredentialResolver credentials,
        ILogger<EmployeeService> logger,
        IEmployeePhotoStorage photoStorage)
    {
        _dbContext = dbContext;
        _auditService = auditService;
        _driverFactory = driverFactory;
        _settings = settings;
        _credentials = credentials;
        _logger = logger;
        _photoStorage = photoStorage;
    }

    public async Task<PagedResult<EmployeeDto>> ListAsync(
        int page,
        int pageSize,
        Guid? departmentId,
        string? status,
        Guid? accessLevelId,
        string? search,
        CancellationToken cancellationToken, string sort = "name")
    {
        var query = _dbContext.Employees.AsNoTracking();
        if (departmentId.HasValue)
        {
            query = query.Where(employee => employee.DepartmentId == departmentId.Value);
        }

        if (!string.IsNullOrWhiteSpace(status))
        {
            query = query.Where(employee => EF.Functions.ILike(employee.Status, status.Trim()));
        }

        if (accessLevelId.HasValue)
        {
            query = query.Where(employee => employee.AccessLevelId == accessLevelId.Value);
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = $"%{EscapeLikePattern(search.Trim())}%";
            var departmentIds = await _dbContext.Departments.AsNoTracking().Where(x => EF.Functions.ILike(x.Name, pattern)).Select(x => x.Id).ToListAsync(cancellationToken);
            var shiftIds = await _dbContext.Shifts.AsNoTracking().Where(x => EF.Functions.ILike(x.Name, pattern)).Select(x => x.Id).ToListAsync(cancellationToken);
            var levelIds = await _dbContext.AccessLevels.AsNoTracking().Where(x => EF.Functions.ILike(x.Name, pattern)).Select(x => x.Id).ToListAsync(cancellationToken);
            query = query.Where(employee =>
                EF.Functions.ILike(employee.EmpCode, pattern) ||
                EF.Functions.ILike(employee.FullName, pattern) ||
                (employee.DepartmentId != null && departmentIds.Contains(employee.DepartmentId.Value)) ||
                (employee.ShiftId != null && shiftIds.Contains(employee.ShiftId.Value)) ||
                (employee.AccessLevelId != null && levelIds.Contains(employee.AccessLevelId.Value)));
        }

        var total = await query.CountAsync(cancellationToken);
        var skip = Math.Min(((long)page - 1) * pageSize, int.MaxValue);
        // Sort before paging so directory order is consistent for all matching records.
        var ordered = sort switch
        {
            "name-desc" => query.OrderByDescending(employee => employee.FullName).ThenBy(employee => employee.EmpCode),
            "code" => query.OrderBy(employee => employee.EmpCode).ThenBy(employee => employee.FullName),
            _ => query.OrderBy(employee => employee.FullName).ThenBy(employee => employee.EmpCode)
        };
        var rows = await RowQuery(ordered
            .ThenBy(employee => employee.Id)
            .Skip((int)skip)
            .Take(pageSize))
            .ToListAsync(cancellationToken);

        return new PagedResult<EmployeeDto>(await ToDtosAsync(rows, cancellationToken), total, page, pageSize);
    }

    public async Task<EmployeeDto?> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        var row = await RowQuery(_dbContext.Employees.AsNoTracking().Where(employee => employee.Id == id))
            .SingleOrDefaultAsync(cancellationToken);
        return row is null ? null : (await ToDtosAsync([row], cancellationToken)).SingleOrDefault();
    }

    public async Task<Result<EmployeeDto>> CreateAsync(
        CreateEmployeeRequest request,
        CancellationToken cancellationToken)
    {
        var empCode = request.EmpCode.Trim().ToUpperInvariant();
        var duplicate = await _dbContext.Employees.AnyAsync(
            employee => employee.EmpCode.ToLower() == empCode.ToLower(),
            cancellationToken);
        if (duplicate)
        {
            return Result<EmployeeDto>.Fail("Employee code already exists.", "DUPLICATE_EMPLOYEE_CODE");
        }

        var invalidReference = await ValidateReferencesAsync(
            request.DepartmentId,
            request.ShiftId,
            request.AccessLevelId,
            request.PunchPolicyId,
            cancellationToken);
        if (invalidReference is not null)
        {
            return Result<EmployeeDto>.Fail(invalidReference, "INVALID_REFERENCE");
        }

        // Explicit creation default only: existing employees are never reassigned by a settings change.
        var shiftId = request.ShiftId ?? await _settings.GetDefaultShiftIdAsync(cancellationToken);

        var employee = new AppEmployee
        {
            Id = Guid.NewGuid(),
            EmpCode = empCode,
            FullName = request.FullName.Trim(),
            DepartmentId = request.DepartmentId,
            ShiftId = shiftId,
            AccessLevelId = request.AccessLevelId,
            PunchPolicyId = request.PunchPolicyId,
            Status = "active"
        };

        await using var transaction = await _dbContext.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            _dbContext.Employees.Add(employee);
            await _dbContext.SaveChangesAsync(cancellationToken);
            await _auditService.LogAsync(
                "employee.create",
                "Employee",
                employee.Id,
                new { employee.EmpCode, employee.FullName },
                cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (IsUniqueViolation(exception))
        {
            await transaction.RollbackAsync(cancellationToken);
            return Result<EmployeeDto>.Fail("Employee code already exists.", "DUPLICATE_EMPLOYEE_CODE");
        }

        var created = await GetAsync(employee.Id, cancellationToken);
        return created is null
            ? Result<EmployeeDto>.Fail("Created employee could not be loaded.", "LOAD_FAILED")
            : Result<EmployeeDto>.Ok(created);
    }

    public async Task<Result<EmployeeDto>> UpdateAsync(
        Guid id,
        UpdateEmployeeRequest request,
        CancellationToken cancellationToken)
    {
        var employee = await _dbContext.Employees.SingleOrDefaultAsync(
            candidate => candidate.Id == id,
            cancellationToken);
        if (employee is null)
        {
            return Result<EmployeeDto>.Fail("Employee was not found.", "NOT_FOUND");
        }

        var invalidReference = await ValidateReferencesAsync(
            request.DepartmentId,
            request.ShiftId,
            request.AccessLevelId,
            request.PunchPolicyId,
            cancellationToken);
        if (invalidReference is not null)
        {
            return Result<EmployeeDto>.Fail(invalidReference, "INVALID_REFERENCE");
        }

        var previous = new
        {
            employee.FullName,
            employee.DepartmentId,
            employee.ShiftId,
            employee.AccessLevelId,
            employee.PunchPolicyId
        };
        employee.FullName = request.FullName.Trim();
        employee.DepartmentId = request.DepartmentId;
        employee.ShiftId = request.ShiftId;
        employee.AccessLevelId = request.AccessLevelId;
        employee.PunchPolicyId = request.PunchPolicyId;

        await using var transaction = await _dbContext.Database.BeginTransactionAsync(cancellationToken);
        await _dbContext.SaveChangesAsync(cancellationToken);
        await _auditService.LogAsync(
            "employee.update",
            "Employee",
            employee.Id,
            new { previous, employee.FullName, employee.DepartmentId, employee.ShiftId, employee.AccessLevelId, employee.PunchPolicyId },
            cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        var updated = await GetAsync(employee.Id, cancellationToken);
        return updated is null
            ? Result<EmployeeDto>.Fail("Updated employee could not be loaded.", "LOAD_FAILED")
            : Result<EmployeeDto>.Ok(updated);
    }

    public async Task<Result> DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        var employee = await _dbContext.Employees.SingleOrDefaultAsync(
            candidate => candidate.Id == id,
            cancellationToken);
        if (employee is null)
        {
            return Result.Fail("Employee was not found.", "NOT_FOUND");
        }

        if (employee.Status == "inactive")
        {
            return Result.Ok();
        }

        await using var transaction = await _dbContext.Database.BeginTransactionAsync(cancellationToken);
        employee.Status = "inactive";
        await _dbContext.SaveChangesAsync(cancellationToken);
        await _auditService.LogAsync(
            "employee.delete",
            "Employee",
            employee.Id,
            new { employee.EmpCode, SoftDeleted = true },
            cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Result.Ok();
    }

    public async Task<Result<EmployeeCredentialDto>> AddCredentialAsync(
        Guid employeeId,
        AddEmployeeCredentialRequest request,
        CancellationToken cancellationToken)
    {
        var employee = await _dbContext.Employees.AsNoTracking().SingleOrDefaultAsync(
            candidate => candidate.Id == employeeId,
            cancellationToken);
        if (employee is null)
        {
            return Result<EmployeeCredentialDto>.Fail("Employee was not found.", "NOT_FOUND_EMPLOYEE");
        }

        if (employee.Status != "active")
        {
            return Result<EmployeeCredentialDto>.Fail("Credentials cannot be added to an inactive employee.", "EMPLOYEE_INACTIVE");
        }

        var deviceExists = await _dbContext.Devices.AnyAsync(
            device => device.Id == request.DeviceId,
            cancellationToken);
        if (!deviceExists)
        {
            return Result<EmployeeCredentialDto>.Fail("Device was not found.", "NOT_FOUND_DEVICE");
        }

        var credentialType = request.CredentialType.Trim().ToLowerInvariant();
        var duplicate = await _dbContext.EmployeeCredentials.AnyAsync(credential =>
            credential.EmployeeId == employeeId &&
            credential.DeviceId == request.DeviceId &&
            credential.CredentialType == credentialType,
            cancellationToken);
        if (duplicate)
        {
            return Result<EmployeeCredentialDto>.Fail(
                "This employee already has this credential type on the selected device.",
                "DUPLICATE_CREDENTIAL");
        }

        var credential = new AppEmployeeCredential
        {
            Id = Guid.NewGuid(),
            EmployeeId = employeeId,
            DeviceId = request.DeviceId,
            CredentialType = credentialType,
            Status = "pending",
            EnrolledAt = DateTime.UtcNow
        };

        _dbContext.EmployeeCredentials.Add(credential);
        try
        {
            await _dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (IsUniqueViolation(exception))
        {
            return Result<EmployeeCredentialDto>.Fail(
                "This employee already has this credential type on the selected device.",
                "DUPLICATE_CREDENTIAL");
        }

        await TryAuditAsync(
            "employee.credential.add",
            employeeId,
            new { credential.Id, credential.DeviceId, credential.CredentialType, credential.Status },
            cancellationToken);
        return Result<EmployeeCredentialDto>.Ok(ToCredentialDto(credential));
    }

    public async Task<IReadOnlyList<EmployeeCredentialDto>> ListCredentialsAsync(Guid employeeId, CancellationToken cancellationToken)
        => await _dbContext.EmployeeCredentials.AsNoTracking().Where(x => x.EmployeeId == employeeId)
            .OrderBy(x => x.DeviceId).ThenBy(x => x.CredentialType)
            .Select(x => new EmployeeCredentialDto(x.Id, x.EmployeeId, x.DeviceId, x.CredentialType, x.TemplateRef, x.Status, x.EnrolledAt))
            .ToListAsync(cancellationToken);

    public async Task<Result> RemoveCredentialAsync(
        Guid employeeId,
        Guid credentialId,
        CancellationToken cancellationToken)
    {
        var employeeExists = await _dbContext.Employees.AnyAsync(
            employee => employee.Id == employeeId,
            cancellationToken);
        if (!employeeExists)
        {
            return Result.Fail("Employee was not found.", "NOT_FOUND_EMPLOYEE");
        }

        var credential = await _dbContext.EmployeeCredentials.SingleOrDefaultAsync(
            candidate => candidate.Id == credentialId && candidate.EmployeeId == employeeId,
            cancellationToken);
        if (credential is null)
        {
            return Result.Fail("Credential was not found for this employee.", "NOT_FOUND_CREDENTIAL");
        }

        _dbContext.EmployeeCredentials.Remove(credential);
        await _dbContext.SaveChangesAsync(cancellationToken);
        await TryAuditAsync(
            "employee.credential.remove",
            employeeId,
            new { credential.Id, credential.DeviceId, credential.CredentialType },
            cancellationToken);
        return Result.Ok();
    }

    public async Task<Result<CredentialEnrollmentResult>> EnrollCredentialAsync(
        Guid employeeId,
        Guid credentialId,
        CancellationToken cancellationToken)
    {
        var employee = await _dbContext.Employees.AsNoTracking().SingleOrDefaultAsync(
            candidate => candidate.Id == employeeId,
            cancellationToken);
        if (employee is null)
        {
            return Result<CredentialEnrollmentResult>.Fail("Employee was not found.", "NOT_FOUND_EMPLOYEE");
        }

        if (employee.Status != "active")
        {
            return Result<CredentialEnrollmentResult>.Fail("Inactive employees cannot be enrolled.", "EMPLOYEE_INACTIVE");
        }

        var credential = await _dbContext.EmployeeCredentials.SingleOrDefaultAsync(
            candidate => candidate.Id == credentialId && candidate.EmployeeId == employeeId,
            cancellationToken);
        if (credential is null)
        {
            return Result<CredentialEnrollmentResult>.Fail("Credential was not found for this employee.", "NOT_FOUND_CREDENTIAL");
        }

        var device = await _dbContext.Devices.AsNoTracking().SingleOrDefaultAsync(
            candidate => candidate.Id == credential.DeviceId,
            cancellationToken);
        if (device is null)
        {
            return Result<CredentialEnrollmentResult>.Fail("Credential device was not found.", "NOT_FOUND_DEVICE");
        }

        IDeviceDriver driver;
        DeviceConnection connection;
        try
        {
            driver = _driverFactory.Create(device.Brand);
            connection = _credentials.Connection(device);
        }
        catch (NotSupportedException)
        {
            _logger.LogWarning("Credential enrollment uses unsupported device brand {Brand}", device.Brand);
            return Result<CredentialEnrollmentResult>.Ok(new CredentialEnrollmentResult(
                credential.Id,
                false,
                "Device brand is not supported.",
                credential.Status,
                false));
        }
        catch (JsonException exception)
        {
            _logger.LogWarning(exception, "Device {DeviceId} has invalid connection configuration", device.Id);
            return Result<CredentialEnrollmentResult>.Fail(
                "Device connection configuration is invalid.",
                "INVALID_DEVICE_CONFIGURATION");
        }

        if (!driver.SupportsCredentialEnrollment)
        {
            var unsupported = new CredentialEnrollmentResult(
                credential.Id,
                false,
                $"{driver.Brand} credential enrollment is not implemented.",
                credential.Status,
                false);
            await TryAuditAsync("employee.credential.enroll", employeeId, unsupported, cancellationToken);
            return Result<CredentialEnrollmentResult>.Ok(unsupported);
        }

        DeviceConnectionCheck connectionCheck;
        try
        {
            connectionCheck = await driver.TestConnectionAsync(connection, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Device {DeviceId} connection check failed before enrollment", device.Id);
            connectionCheck = new DeviceConnectionCheck(false, "Device connection check failed.", null);
        }

        if (!connectionCheck.Connected)
        {
            credential.Status = "failed";
            await _dbContext.SaveChangesAsync(cancellationToken);
            var disconnected = new CredentialEnrollmentResult(
                credential.Id,
                false,
                connectionCheck.Message,
                credential.Status,
                true);
            await TryAuditAsync("employee.credential.enroll", employeeId, disconnected, cancellationToken);
            return Result<CredentialEnrollmentResult>.Ok(disconnected);
        }

        DeviceEnrollmentResult enrollment;
        try
        {
            enrollment = await driver.EnrollAsync(
                connection,
                employee.EmpCode,
                credential.CredentialType,
                cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Credential enrollment failed for employee {EmployeeId} on device {DeviceId}", employeeId, device.Id);
            enrollment = new DeviceEnrollmentResult(false, "Device enrollment failed.", null);
        }

        if (enrollment.IsSupported && enrollment.Succeeded)
        {
            credential.TemplateRef = enrollment.TemplateRef;
            credential.Status = "active";
            credential.EnrolledAt = DateTime.UtcNow;
        }
        else if (enrollment.IsSupported)
        {
            credential.Status = "failed";
        }

        await _dbContext.SaveChangesAsync(cancellationToken);
        var result = new CredentialEnrollmentResult(
            credential.Id,
            enrollment.Succeeded,
            enrollment.Message,
            credential.Status,
            enrollment.IsSupported);
        await TryAuditAsync("employee.credential.enroll", employeeId, result, cancellationToken);
        return Result<CredentialEnrollmentResult>.Ok(result);
    }

    public async Task<Result<EmployeeDto>> AssignAccessLevelAsync(Guid employeeId, AssignAccessLevelRequest request, CancellationToken cancellationToken)
    {
        var employee = await _dbContext.Employees.SingleOrDefaultAsync(x => x.Id == employeeId, cancellationToken);
        if (employee is null) return Result<EmployeeDto>.Fail("Employee was not found.", "NOT_FOUND_EMPLOYEE");
        if (!await _dbContext.AccessLevels.AnyAsync(x => x.Id == request.AccessLevelId, cancellationToken))
            return Result<EmployeeDto>.Fail("Access level was not found.", "INVALID_REFERENCE");
        var previous = employee.AccessLevelId;
        employee.AccessLevelId = request.AccessLevelId;
        await using var transaction = await _dbContext.Database.BeginTransactionAsync(cancellationToken);
        await _dbContext.SaveChangesAsync(cancellationToken);
        await _auditService.LogAsync("employee.access-level.assign", "Employee", employeeId,
            new { PreviousAccessLevelId = previous, request.AccessLevelId }, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        var updated = await GetAsync(employeeId, cancellationToken);
        return updated is null ? Result<EmployeeDto>.Fail("Updated employee could not be loaded.", "LOAD_FAILED") : Result<EmployeeDto>.Ok(updated);
    }

    public async Task<IReadOnlyList<EmployeeOverrideDto>> ListOverridesAsync(Guid employeeId, CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        return await (from item in _dbContext.EmployeeDoorOverrides.AsNoTracking()
                      join door in _dbContext.Doors.AsNoTracking() on item.DoorId equals door.Id into doors
                      from door in doors.DefaultIfEmpty()
                      where item.EmployeeId == employeeId
                      orderby item.ValidTo descending, item.ValidFrom descending
                      select new EmployeeOverrideDto(item.Id, item.EmployeeId, item.DoorId, door == null ? null : door.Name,
                          item.Allowed, item.ValidFrom, item.ValidTo, item.Reason,
                          (item.ValidFrom == null || item.ValidFrom <= now) && (item.ValidTo == null || item.ValidTo >= now)))
            .ToListAsync(cancellationToken);
    }

    public async Task<Result<Guid>> AddOverrideAsync(Guid employeeId, CreateEmployeeOverrideRequest request, CancellationToken cancellationToken)
    {
        if (!await _dbContext.Employees.AnyAsync(x => x.Id == employeeId, cancellationToken))
            return Result<Guid>.Fail("Employee was not found.", "NOT_FOUND_EMPLOYEE");
        if (!await _dbContext.Doors.AnyAsync(x => x.Id == request.DoorId, cancellationToken))
            return Result<Guid>.Fail("Door was not found.", "NOT_FOUND_DOOR");
        var item = new AppEmployeeDoorOverride { Id = Guid.NewGuid(), EmployeeId = employeeId, DoorId = request.DoorId,
            Allowed = request.Allowed, ValidFrom = request.ValidFrom, ValidTo = request.ValidTo, Reason = request.Reason?.Trim() };
        _dbContext.EmployeeDoorOverrides.Add(item);
        await using var transaction = await _dbContext.Database.BeginTransactionAsync(cancellationToken);
        await _dbContext.SaveChangesAsync(cancellationToken);
        await _auditService.LogAsync("employee.override.create", "Employee", employeeId,
            new { OverrideId = item.Id, item.DoorId, item.Allowed, item.ValidFrom, item.ValidTo, item.Reason }, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Result<Guid>.Ok(item.Id);
    }

    public async Task<Result> RemoveOverrideAsync(Guid employeeId, Guid overrideId, CancellationToken cancellationToken)
    {
        var item = await _dbContext.EmployeeDoorOverrides.SingleOrDefaultAsync(x => x.Id == overrideId && x.EmployeeId == employeeId, cancellationToken);
        if (item is null) return Result.Fail("Override was not found for this employee.", "NOT_FOUND_OVERRIDE");
        _dbContext.EmployeeDoorOverrides.Remove(item);
        await using var transaction = await _dbContext.Database.BeginTransactionAsync(cancellationToken);
        await _dbContext.SaveChangesAsync(cancellationToken);
        await _auditService.LogAsync("employee.override.remove", "Employee", employeeId,
            new { OverrideId = item.Id, item.DoorId }, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Result.Ok();
    }

    public async Task<Result<EmployeeSyncResult>> SyncAsync(Guid employeeId, CancellationToken cancellationToken)
    {
        var employee = await _dbContext.Employees.AsNoTracking().SingleOrDefaultAsync(x => x.Id == employeeId, cancellationToken);
        if (employee is null) return Result<EmployeeSyncResult>.Fail("Employee was not found.", "NOT_FOUND_EMPLOYEE");
        if (employee.Status != "active") return Result<EmployeeSyncResult>.Fail("Inactive employees cannot be synchronized.", "EMPLOYEE_INACTIVE");
        var deviceIds = await _dbContext.EmployeeCredentials.Where(x => x.EmployeeId == employeeId).Select(x => x.DeviceId).ToListAsync(cancellationToken);
        if (employee.AccessLevelId is Guid accessId)
        {
            var linked = await (from link in _dbContext.AccessLevelDoors
                                join doorLink in _dbContext.Set<AppDoorDevice>() on link.DoorId equals doorLink.DoorId
                                where link.AccessLevelId == accessId select doorLink.DeviceId).ToListAsync(cancellationToken);
            deviceIds.AddRange(linked);
        }
        var devices = await _dbContext.Devices.AsNoTracking().Where(x => deviceIds.Contains(x.Id)).Distinct().ToListAsync(cancellationToken);
        var statuses = new List<EmployeeDeviceSyncStatus>();
        foreach (var device in devices)
        {
            try
            {
                var driver = _driverFactory.Create(device.Brand);
                var connection = _credentials.Connection(device);
                var check = await driver.TestConnectionAsync(connection, cancellationToken);
                var operation = check.Connected
                    ? await driver.SyncEmployeeAccessAsync(connection, employee.EmpCode, employee.AccessLevelId, cancellationToken)
                    : new DeviceDriverOperationResult(false, check.Message, false);
                statuses.Add(new(device.Id, operation.Succeeded, operation.Message, operation.IsSupported));
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
            catch (Exception exception)
            {
                _logger.LogWarning(exception, "Employee access sync failed on device {DeviceId}", device.Id);
                statuses.Add(new(device.Id, false, "Device synchronization failed.", true));
            }
        }
        var result = new EmployeeSyncResult(employeeId, statuses.All(x => x.Succeeded), statuses);
        await TryAuditAsync("employee.access.sync", employeeId, new { result.Succeeded, Devices = statuses }, cancellationToken);
        return Result<EmployeeSyncResult>.Ok(result);
    }

    private async Task<string?> ValidateReferencesAsync(
        Guid? departmentId,
        Guid? shiftId,
        Guid? accessLevelId,
        Guid? punchPolicyId,
        CancellationToken cancellationToken)
    {
        if (departmentId.HasValue && !await _dbContext.Departments.AnyAsync(
                department => department.Id == departmentId.Value,
                cancellationToken))
        {
            return "Department was not found.";
        }

        if (shiftId.HasValue && !await _dbContext.Shifts.AnyAsync(
                shift => shift.Id == shiftId.Value,
                cancellationToken))
        {
            return "Shift was not found.";
        }

        if (accessLevelId.HasValue && !await _dbContext.AccessLevels.AnyAsync(
                level => level.Id == accessLevelId.Value,
                cancellationToken))
        {
            return "Access level was not found.";
        }

        if (punchPolicyId.HasValue && !await _dbContext.PunchPolicies.AnyAsync(
                policy => policy.Id == punchPolicyId.Value,
                cancellationToken))
        {
            return "Punch policy was not found.";
        }

        return null;
    }

    private async Task TryAuditAsync(
        string action,
        Guid employeeId,
        object details,
        CancellationToken cancellationToken)
    {
        try
        {
            await _auditService.LogAsync(action, "Employee", employeeId, details, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Failed to write audit record for {Action} on employee {EmployeeId}", action, employeeId);
        }
    }

    private static EmployeeCredentialDto ToCredentialDto(AppEmployeeCredential credential)
        => new(
            credential.Id,
            credential.EmployeeId,
            credential.DeviceId,
            credential.CredentialType,
            credential.TemplateRef,
            credential.Status,
            credential.EnrolledAt);



    private static string? GetConfigValue(JsonElement config, string name)
    {
        if (config.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        foreach (var property in config.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase) &&
                property.Value.ValueKind == JsonValueKind.String)
            {
                return property.Value.GetString();
            }
        }

        return null;
    }

    private static IQueryable<EmployeeRow> RowQuery(IQueryable<AppEmployee> query)
        => query.Select(employee => new EmployeeRow(employee.Id, employee.EmpCode, employee.FullName, employee.DepartmentId,
            employee.ShiftId, employee.AccessLevelId, employee.PunchPolicyId, employee.Status, employee.JoinedAt,
            employee.PhotoStorageKey, employee.PhotoContentType, employee.PhotoSizeBytes));

    private async Task<List<EmployeeDto>> ToDtosAsync(List<EmployeeRow> rows, CancellationToken cancellationToken)
    {
        var departmentIds = rows.Where(x => x.DepartmentId.HasValue).Select(x => x.DepartmentId!.Value).Distinct().ToArray();
        var shiftIds = rows.Where(x => x.ShiftId.HasValue).Select(x => x.ShiftId!.Value).Distinct().ToArray();
        var levelIds = rows.Where(x => x.AccessLevelId.HasValue).Select(x => x.AccessLevelId!.Value).Distinct().ToArray();
        var policyIds = rows.Where(x => x.PunchPolicyId.HasValue).Select(x => x.PunchPolicyId!.Value).Distinct().ToArray();
        var departments = departmentIds.Length == 0 ? [] : await _dbContext.Departments.AsNoTracking().Where(x => departmentIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Name, cancellationToken);
        var shifts = shiftIds.Length == 0 ? [] : await _dbContext.Shifts.AsNoTracking().Where(x => shiftIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Name, cancellationToken);
        var levels = levelIds.Length == 0 ? [] : await _dbContext.AccessLevels.AsNoTracking().Where(x => levelIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Name, cancellationToken);
        var policies = policyIds.Length == 0 ? [] : await _dbContext.PunchPolicies.AsNoTracking().Where(x => policyIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Name, cancellationToken);
        string? Name(Dictionary<Guid, string> map, Guid? id) => id is Guid key && map.TryGetValue(key, out var value) ? value : null;
        return rows.Select(row => new EmployeeDto(row.Id, row.EmpCode, row.FullName, row.DepartmentId, Name(departments, row.DepartmentId),
            row.ShiftId, Name(shifts, row.ShiftId), row.AccessLevelId, Name(levels, row.AccessLevelId),
            row.PunchPolicyId, Name(policies, row.PunchPolicyId), row.Status, row.JoinedAt,
            HasPhoto: !string.IsNullOrWhiteSpace(row.PhotoStorageKey),
            PhotoUrl: !string.IsNullOrWhiteSpace(row.PhotoStorageKey) ? $"/api/v1/employees/{row.Id}/photo/{row.PhotoStorageKey}" : null,
            PhotoUpdatedAt: row.PhotoSizeBytes.HasValue ? DateTime.UtcNow : null,
            PhotoContentType: row.PhotoContentType)).ToList();
    }

    private sealed record EmployeeRow(Guid Id, string EmpCode, string FullName, Guid? DepartmentId, Guid? ShiftId,
        Guid? AccessLevelId, Guid? PunchPolicyId, string Status, DateOnly? JoinedAt,
        string? PhotoStorageKey, string? PhotoContentType, long? PhotoSizeBytes);

    private static bool IsUniqueViolation(DbUpdateException exception)
        => exception.GetBaseException() is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation
        };

    private static string EscapeLikePattern(string value)
        => value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("%", "\\%", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal);

    // Photo management methods
    public async Task<Result<EmployeePhotoDto>> UploadPhotoAsync(Guid id, Stream stream, string contentType, CancellationToken cancellationToken)
    {
        var employee = await _dbContext.Employees.SingleOrDefaultAsync(e => e.Id == id, cancellationToken);
        if (employee is null)
            return Result<EmployeePhotoDto>.Fail("Employee was not found.", "NOT_FOUND");

        var previousKey = employee.PhotoStorageKey;
        try
        {
            var storageKey = await _photoStorage.StoreAsync(employee.Id, stream, contentType, cancellationToken);

            employee.PhotoStorageKey = storageKey;
            employee.PhotoContentType = contentType;
            employee.PhotoSizeBytes = stream.Length;

            await _dbContext.SaveChangesAsync(cancellationToken);
            if (!string.IsNullOrWhiteSpace(previousKey))
            {
                try { await _photoStorage.DeleteAsync(employee.Id, previousKey, cancellationToken); }
                catch (Exception ex) when (ex is not OperationCanceledException) { _logger.LogWarning("Previous employee photo cleanup failed"); }
            }
            await _auditService.LogAsync("employee.photo.upload", "Employee", employee.Id,
                new { storageKey, contentType, stream.Length }, cancellationToken);

            var photoUrl = _photoStorage.GetPublicUrl(employee.Id, employee.PhotoStorageKey);
            var photoDto = new EmployeePhotoDto(
                true, photoUrl, DateTime.UtcNow, stream.Length, contentType);

            return Result<EmployeePhotoDto>.Ok(photoDto);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to upload photo for employee {EmployeeId}", id);
            return Result<EmployeePhotoDto>.Fail($"Failed to upload photo: {ex.Message}", "UPLOAD_FAILED");
        }
    }

    public async Task<Result<Stream>> GetPhotoAsync(Guid id, CancellationToken cancellationToken)
    {
        var employee = await _dbContext.Employees.AsNoTracking().SingleOrDefaultAsync(e => e.Id == id, cancellationToken);
        if (employee is null)
            return Result<Stream>.Fail("Employee was not found.", "NOT_FOUND");

        if (string.IsNullOrWhiteSpace(employee.PhotoStorageKey))
            return Result<Stream>.Fail("Employee has no photo.", "NOT_FOUND");

        try
        {
            var stream = await _photoStorage.GetAsync(employee.Id, employee.PhotoStorageKey!, cancellationToken);
            if (stream is null)
                return Result<Stream>.Fail("Photo file not found.", "NOT_FOUND");

            return Result<Stream>.Ok(stream);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to retrieve photo for employee {EmployeeId}", id);
            return Result<Stream>.Fail($"Failed to retrieve photo: {ex.Message}", "RETRIEVAL_FAILED");
        }
    }

    public async Task<Result> DeletePhotoAsync(Guid id, CancellationToken cancellationToken)
    {
        var employee = await _dbContext.Employees.SingleOrDefaultAsync(e => e.Id == id, cancellationToken);
        if (employee is null)
            return Result.Fail("Employee was not found.", "NOT_FOUND");

        if (string.IsNullOrWhiteSpace(employee.PhotoStorageKey))
            return Result.Fail("Employee has no photo.", "NOT_FOUND");

        try
        {
            var deleted = await _photoStorage.DeleteAsync(employee.Id, employee.PhotoStorageKey!, cancellationToken);
            if (!deleted)
                return Result.Fail("Photo file not found.", "NOT_FOUND");

            employee.PhotoStorageKey = null;
            employee.PhotoContentType = null;
            employee.PhotoSizeBytes = null;

            await _dbContext.SaveChangesAsync(cancellationToken);
            await _auditService.LogAsync("employee.photo.delete", "Employee", employee.Id,
                new { previousStorageKey = employee.PhotoStorageKey }, cancellationToken);

            return Result.Ok();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to delete photo for employee {EmployeeId}", id);
            return Result.Fail($"Failed to delete photo: {ex.Message}", "DELETE_FAILED");
        }
    }

    public async Task<Result<EmployeeDto>> RemovePhotoAsync(Guid id, CancellationToken cancellationToken)
    {
        var deleteResult = await DeletePhotoAsync(id, cancellationToken);
        if (!deleteResult.IsSuccess)
            return Result<EmployeeDto>.Fail(deleteResult.Error!, deleteResult.ErrorCode);

        var updated = await GetAsync(id, cancellationToken);
        return updated is null
            ? Result<EmployeeDto>.Fail("Updated employee could not be loaded.", "LOAD_FAILED")
            : Result<EmployeeDto>.Ok(updated);
    }
}
