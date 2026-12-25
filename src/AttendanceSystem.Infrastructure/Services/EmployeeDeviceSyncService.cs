using AttendanceSystem.Application.Abstractions;
using AttendanceSystem.Application.DTOs.Devices;
using AttendanceSystem.Application.Licensing;
using AttendanceSystem.DAL;
using AttendanceSystem.Infrastructure.Persistence;
using AttendanceSystem.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace AttendanceSystem.Infrastructure.Services;

/// <summary>
/// Pushes employee identities (and card numbers when present) to devices, records per employee/device status,
/// and never deletes device users. Biometric templates stay on the device: this service has no template storage.
/// </summary>
public sealed class EmployeeDeviceSyncService(
    AppDbContext db,
    IDeviceDriverFactory driverFactory,
    DeviceCredentialResolver credentials,
    ILicenseEnforcement license,
    IAuditService audit,
    ILogger<EmployeeDeviceSyncService> logger)
{
    public async Task<DeviceEmployeeSyncResultDto> SyncAsync(DeviceEmployeeSyncRequest request, CancellationToken cancellationToken)
    {
        var enforcement = await license.GetAsync(cancellationToken);
        if (!enforcement.AllowManagementWrites)
            return new([new DeviceEmployeeSyncItem(Guid.Empty, string.Empty, Guid.Empty, string.Empty, false,
                DeviceErrorCode.Rejected, "License is restricted; employee synchronization is a management operation.")], DateTimeOffset.UtcNow);

        var employeesQuery = db.Employees.Where(x => x.Status == "active");
        if (request.EmployeeIds is { Count: > 0 }) employeesQuery = employeesQuery.Where(x => request.EmployeeIds.Contains(x.Id));
        var employees = await employeesQuery.Select(x => new { x.Id, x.EmpCode, x.FullName }).ToListAsync(cancellationToken);

        var devicesQuery = db.Devices.Where(x => x.IsEnabled);
        if (request.DeviceIds is { Count: > 0 }) devicesQuery = devicesQuery.Where(x => request.DeviceIds.Contains(x.Id));
        var devices = await devicesQuery.ToListAsync(cancellationToken);

        var items = new List<DeviceEmployeeSyncItem>();
        foreach (var device in devices)
        {
            await using var operation = await DeviceFleetOperation.TryAcquireAsync(db, device.Id, cancellationToken);
            if (operation is null)
            {
                foreach (var employee in employees)
                    items.Add(new(employee.Id, employee.EmpCode, device.Id, device.Name, false, DeviceErrorCode.DeviceBusy, "Another device operation is running."));
                continue;
            }
            await db.Entry(device).ReloadAsync(cancellationToken);
            if (db.Entry(device).State == EntityState.Detached || !device.IsEnabled) continue;
            foreach (var employee in employees)
            {
                cancellationToken.ThrowIfCancellationRequested();
                items.Add(await SyncOneAsync(employee.Id, employee.EmpCode, employee.FullName, device, request.IncludeCredentials, cancellationToken));
            }
        }

        try
        {
            await audit.LogAsync("device.employee.sync", "Device", null,
                new { request.EmployeeIds, request.DeviceIds, request.Reason, Succeeded = items.Count(x => x.Succeeded), Failed = items.Count(x => !x.Succeeded) },
                cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogWarning(exception, "Unable to audit employee device synchronization");
        }

        return new DeviceEmployeeSyncResultDto(items, DateTimeOffset.UtcNow);
    }

    // Local inbound identity mapping only; never sends a command to the terminal.
    public async Task<string?> MapAttendanceIdentityAsync(Guid deviceId, string machineUserId, string employeeCode, CancellationToken ct, string? expectedPreviousMachineUserId = null)
    {
        if (!(await license.GetAsync(ct)).AllowManagementWrites) return "License is restricted.";
        machineUserId = machineUserId.Trim();
        employeeCode = employeeCode.Trim();
        if (machineUserId.Length is 0 or > 24 || employeeCode.Length is 0 or > 100)
            return "Provide the exact machine user ID and employee code.";
        await using var operation = await DeviceFleetOperation.TryAcquireAsync(db, deviceId, ct);
        if (operation is null) return "Device operation in progress; retry after it completes.";
        if (!await db.Devices.AnyAsync(x => x.Id == deviceId && x.Brand == "zkteco", ct))
            return "Mapping is available for registered ZKTeco devices only.";
        await using var transaction = db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(ct) : null;
        if (db.Database.IsRelational())
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtext({"device:" + deviceId.ToString("N")}))", ct);
        var normalizedCode = employeeCode.ToUpperInvariant();
        var normalizedMachine = machineUserId.ToUpperInvariant();
        var employees = await db.Employees.Where(x => x.Status == "active" && (x.EmpCode.ToUpper() == normalizedCode || x.EmpCode.ToUpper() == normalizedMachine)).ToListAsync(ct);
        var matches = employees.Where(x => string.Equals(x.EmpCode, employeeCode, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (matches.Length != 1) return "Employee code must identify exactly one active employee.";
        var employee = matches[0];
        if (employees.Any(x => x.Id != employee.Id && string.Equals(x.EmpCode, machineUserId, StringComparison.OrdinalIgnoreCase)))
            return "Machine user ID conflicts with another active employee code.";
        if (await db.EmployeeDeviceSyncs.AnyAsync(x => x.DeviceId == deviceId && x.EmployeeId != employee.Id && x.DeviceUserId != null && x.DeviceUserId.ToUpper() == normalizedMachine, ct))
            return "Machine user ID is already assigned to a different employee.";
        var state = await db.EmployeeDeviceSyncs.SingleOrDefaultAsync(x => x.DeviceId == deviceId && x.EmployeeId == employee.Id, ct);
        if (state is null)
        {
            state = new AppEmployeeDeviceSync { Id = Guid.NewGuid(), DeviceId = deviceId, EmployeeId = employee.Id };
            db.EmployeeDeviceSyncs.Add(state);
        }
        var previousMachineUserId = state.DeviceUserId;
        if (previousMachineUserId is not null && previousMachineUserId != machineUserId)
        {
            // Correction requires explicit acknowledgement of the exact existing value, observed
            // unresolved evidence on this device, and no existing valid imported attendance for this employee.
            if (state.Status != "mapped" || expectedPreviousMachineUserId != previousMachineUserId ||
                !await db.UnmatchedDeviceEvents.AnyAsync(x => x.DeviceId == deviceId && x.ResolvedAt == null && x.EmployeeCode == machineUserId, ct) ||
                await db.AttendanceLogs.AnyAsync(x => x.DeviceId == deviceId && x.EmployeeId == employee.Id, ct))
                return "Existing mapping preserved. Correction requires the exact previous ID, unresolved evidence of the new ID on this device, and no imported attendance for this employee on this device.";
        }
        state.DeviceUserId = machineUserId;
        state.Status = "mapped";
        state.LastAttemptAt = DateTimeOffset.UtcNow;
        state.LastError = null;
        state.LastErrorCode = null;
        await db.SaveChangesAsync(ct);
        await audit.LogAsync("device.attendance.identity.map", "Device", deviceId, new { EmployeeId = employee.Id, MachineUserId = machineUserId, PreviousMachineUserId = previousMachineUserId }, ct);
        if (transaction is not null) await transaction.CommitAsync(ct);
        return null;
    }

    private async Task<DeviceEmployeeSyncItem> SyncOneAsync(Guid employeeId, string empCode, string fullName, AppDevice device,
        bool includeCredentials, CancellationToken cancellationToken)
    {
        var state = await db.EmployeeDeviceSyncs.SingleOrDefaultAsync(x => x.EmployeeId == employeeId && x.DeviceId == device.Id, cancellationToken);
        if (state is null)
        {
            state = new AppEmployeeDeviceSync { Id = Guid.NewGuid(), EmployeeId = employeeId, DeviceId = device.Id };
            db.EmployeeDeviceSyncs.Add(state);
        }
        if (device.Brand == "zkteco" && state.DeviceUserId is not null)
            return new DeviceEmployeeSyncItem(employeeId, empCode, device.Id, device.Name, false, DeviceErrorCode.UnsupportedOperation, "Local attendance mapping retained; device employee writes are unsupported.");
        state.LastAttemptAt = DateTimeOffset.UtcNow;

        IDeviceDriver driver;
        DeviceConnection connection;
        try
        {
            driver = driverFactory.Create(device.Brand);
            connection = credentials.Connection(device);
        }
        catch (Exception exception) when (exception is NotSupportedException or InvalidOperationException)
        {
            return Failed(employeeId, empCode, device, DeviceErrorCode.UnsupportedOperation, exception.Message);
        }

        if (!driver.Capabilities.HasFlag(DeviceCapability.EmployeeSync))
            return Failed(employeeId, empCode, device, DeviceErrorCode.UnsupportedOperation, "Driver does not support employee synchronization.");

        var result = await driver.SyncEmployeeAsync(connection, new DeviceUserRecord(empCode, fullName), cancellationToken);
        if (!result.Succeeded)
            return Failed(employeeId, empCode, device, result.Code == DeviceErrorCode.None ? DeviceErrorCode.Rejected : result.Code, result.Message);

        state.DeviceUserId = empCode;
        if (includeCredentials)
        {
            var card = await db.EmployeeCredentials.AsNoTracking()
                .Where(x => x.EmployeeId == employeeId && x.DeviceId == device.Id && x.CredentialType == "card" && x.TemplateRef != null)
                .Select(x => x.TemplateRef).FirstOrDefaultAsync(cancellationToken);
            if (card is not null)
            {
                var cardResult = await driver.SyncCardAsync(connection, new DeviceCardRecord(empCode, card), cancellationToken);
                if (!cardResult.Succeeded)
                    return Failed(employeeId, empCode, device, cardResult.Code == DeviceErrorCode.None ? DeviceErrorCode.Rejected : cardResult.Code, cardResult.Message);
                state.CredentialsSyncedAt = DateTimeOffset.UtcNow;
            }
        }

        state.Status = "synced";
        state.LastSuccessAt = DateTimeOffset.UtcNow;
        state.LastError = null;
        state.LastErrorCode = null;
        await db.SaveChangesAsync(cancellationToken);
        return new DeviceEmployeeSyncItem(employeeId, empCode, device.Id, device.Name, true, DeviceErrorCode.None, "Employee synchronized.");

        DeviceEmployeeSyncItem Failed(Guid id, string code, AppDevice target, DeviceErrorCode failureCode, string message)
        {
            state.Status = failureCode == DeviceErrorCode.UnsupportedOperation ? "unsupported" : "failed";
            state.LastError = message.Length <= 1000 ? message : message[..1000];
            state.LastErrorCode = failureCode.ToString();
            db.SaveChanges();
            return new DeviceEmployeeSyncItem(id, code, target.Id, target.Name, false, failureCode, message);
        }
    }

    public async Task<IReadOnlyList<AppEmployeeDeviceSync>> StatusAsync(Guid? employeeId, Guid? deviceId, CancellationToken cancellationToken)
    {
        var query = db.EmployeeDeviceSyncs.AsNoTracking();
        if (employeeId.HasValue) query = query.Where(x => x.EmployeeId == employeeId.Value);
        if (deviceId.HasValue) query = query.Where(x => x.DeviceId == deviceId.Value);
        return await query.OrderByDescending(x => x.LastAttemptAt).Take(500).ToListAsync(cancellationToken);
    }
}
