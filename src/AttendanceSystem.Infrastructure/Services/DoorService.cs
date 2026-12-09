using AttendanceSystem.Application.Common;
using AttendanceSystem.Application.Abstractions;
using AttendanceSystem.Application.DTOs.Doors;
using AttendanceSystem.Application.Licensing;
using AttendanceSystem.Application.Services;
using AttendanceSystem.DAL;
using AttendanceSystem.Infrastructure.Persistence;
using AttendanceSystem.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using System.Text.Json;

namespace AttendanceSystem.Infrastructure.Services;

public sealed class DoorService : IDoorService
{
    private readonly AppDbContext _dbContext;
    private readonly IDeviceDriverFactory _driverFactory;
    private readonly IAuditService _auditService;
    private readonly ILogger<DoorService> _logger;
    private readonly ILicenseEnforcement _license;
    private readonly DeviceCredentialResolver _credentials;
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, DateTimeOffset> LastOperations = new();

    public DoorService(
        AppDbContext dbContext,
        IDeviceDriverFactory driverFactory,
        IAuditService auditService,
        ILicenseEnforcement license,
        DeviceCredentialResolver credentials,
        ILogger<DoorService> logger)
    {
        _license = license;
        _credentials = credentials;
        _dbContext = dbContext;
        _driverFactory = driverFactory;
        _auditService = auditService;
        _logger = logger;
    }

    public async Task<IReadOnlyList<DoorDto>> ListAsync(CancellationToken cancellationToken)
    {
        var doors = await _dbContext.Doors.AsNoTracking()
            .Include(door => door.DeviceLinks)
            .OrderBy(door => door.Name)
            .ThenBy(door => door.Id)
            .ToListAsync(cancellationToken);
        return doors.Select(ToDto).ToArray();
    }

    public async Task<DoorDto?> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        var door = await _dbContext.Doors.AsNoTracking()
            .Include(candidate => candidate.DeviceLinks)
            .SingleOrDefaultAsync(candidate => candidate.Id == id, cancellationToken);
        return door is null ? null : ToDto(door);
    }

    public async Task<Result<DoorDto>> CreateAsync(
        CreateDoorRequest request,
        CancellationToken cancellationToken)
    {
        var door = new AppDoor
        {
            Id = Guid.NewGuid(),
            Name = request.Name.Trim(),
            LockType = request.LockType.Trim().ToLowerInvariant(),
            Status = "locked"
        };

        _dbContext.Doors.Add(door);
        await _dbContext.SaveChangesAsync(cancellationToken);
        return Result<DoorDto>.Ok(ToDto(door));
    }

    public async Task<Result<DoorDto>> UpdateAsync(
        Guid id,
        UpdateDoorRequest request,
        CancellationToken cancellationToken)
    {
        var door = await _dbContext.Doors
            .Include(candidate => candidate.DeviceLinks)
            .SingleOrDefaultAsync(candidate => candidate.Id == id, cancellationToken);
        if (door is null)
        {
            return Result<DoorDto>.Fail("Door was not found.", "NOT_FOUND");
        }

        door.Name = request.Name.Trim();
        door.LockType = request.LockType.Trim().ToLowerInvariant();
        await _dbContext.SaveChangesAsync(cancellationToken);
        return Result<DoorDto>.Ok(ToDto(door));
    }

    public async Task<Result> DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        var door = await _dbContext.Doors.SingleOrDefaultAsync(
            candidate => candidate.Id == id,
            cancellationToken);
        if (door is null)
        {
            return Result.Fail("Door was not found.", "NOT_FOUND");
        }

        _dbContext.Doors.Remove(door);
        await _dbContext.SaveChangesAsync(cancellationToken);
        return Result.Ok();
    }

    public async Task<Result<DoorDeviceDto>> LinkDeviceAsync(
        Guid doorId,
        LinkDeviceRequest request,
        CancellationToken cancellationToken)
    {
        var doorExists = await _dbContext.Doors.AnyAsync(
            door => door.Id == doorId,
            cancellationToken);
        if (!doorExists)
        {
            return Result<DoorDeviceDto>.Fail("Door was not found.", "NOT_FOUND_DOOR");
        }

        var deviceExists = await _dbContext.Devices.AnyAsync(
            device => device.Id == request.DeviceId,
            cancellationToken);
        if (!deviceExists)
        {
            return Result<DoorDeviceDto>.Fail("Device was not found.", "NOT_FOUND_DEVICE");
        }

        var relationshipExists = await _dbContext.Set<AppDoorDevice>().AnyAsync(
            link => link.DoorId == doorId && link.DeviceId == request.DeviceId,
            cancellationToken);
        if (relationshipExists)
        {
            return Result<DoorDeviceDto>.Fail(
                "This device is already linked to the door.",
                "DUPLICATE_LINK");
        }

        var direction = request.Direction.Trim().ToLowerInvariant();
        var link = new AppDoorDevice
        {
            DoorId = doorId,
            DeviceId = request.DeviceId,
            Direction = direction
        };
        _dbContext.Set<AppDoorDevice>().Add(link);
        await _dbContext.SaveChangesAsync(cancellationToken);

        return Result<DoorDeviceDto>.Ok(new DoorDeviceDto(doorId, request.DeviceId, direction));
    }

    public async Task<Result> UnlinkDeviceAsync(
        Guid doorId,
        Guid deviceId,
        CancellationToken cancellationToken)
    {
        var doorExists = await _dbContext.Doors.AnyAsync(
            door => door.Id == doorId,
            cancellationToken);
        if (!doorExists)
        {
            return Result.Fail("Door was not found.", "NOT_FOUND_DOOR");
        }

        var deviceExists = await _dbContext.Devices.AnyAsync(
            device => device.Id == deviceId,
            cancellationToken);
        if (!deviceExists)
        {
            return Result.Fail("Device was not found.", "NOT_FOUND_DEVICE");
        }

        var link = await _dbContext.Set<AppDoorDevice>().SingleOrDefaultAsync(
            candidate => candidate.DoorId == doorId && candidate.DeviceId == deviceId,
            cancellationToken);
        if (link is null)
        {
            return Result.Fail("Device is not linked to this door.", "NOT_FOUND_LINK");
        }

        _dbContext.Set<AppDoorDevice>().Remove(link);
        await _dbContext.SaveChangesAsync(cancellationToken);
        return Result.Ok();
    }

    public async Task<Result<DoorStatusDto>> GetStatusAsync(
        Guid doorId,
        CancellationToken cancellationToken)
    {
        var door = await _dbContext.Doors.AsNoTracking()
            .Include(candidate => candidate.DeviceLinks)
            .SingleOrDefaultAsync(candidate => candidate.Id == doorId, cancellationToken);
        if (door is null)
        {
            return Result<DoorStatusDto>.Fail("Door was not found.", "NOT_FOUND");
        }

        var targets = await LoadTargetsAsync(door.DeviceLinks, cancellationToken);
        var deviceStatuses = await Task.WhenAll(targets.Select(target => CheckConnectivityAsync(target, cancellationToken)));
        return Result<DoorStatusDto>.Ok(new DoorStatusDto(door.Id, door.Status, deviceStatuses));
    }

    public Task<Result<DoorOperationResult>> UnlockAsync(
        Guid doorId,
        CancellationToken cancellationToken)
        => OperateDoorAsync(doorId, unlock: true, cancellationToken, reason: null);

    public Task<Result<DoorOperationResult>> UnlockAsync(
        Guid doorId,
        string reason,
        CancellationToken cancellationToken)
        => OperateDoorAsync(doorId, unlock: true, cancellationToken, reason);

    public Task<Result<DoorOperationResult>> LockAsync(
        Guid doorId,
        CancellationToken cancellationToken)
        => OperateDoorAsync(doorId, unlock: false, cancellationToken, reason: null);

    public Task<Result<DoorOperationResult>> LockAsync(
        Guid doorId,
        string reason,
        CancellationToken cancellationToken)
        => OperateDoorAsync(doorId, unlock: false, cancellationToken, reason);

    public async Task<DoorUnlockAllResult> UnlockAllAsync(CancellationToken cancellationToken)
        => await UnlockAllAsync(null, cancellationToken);

    public async Task<DoorUnlockAllResult> UnlockAllAsync(string? reason, CancellationToken cancellationToken)
    {
        var enforcement = await _license.GetAsync(cancellationToken);
        if (!enforcement.AllowDoorControl)
            return new DoorUnlockAllResult([new DoorOperationResult(Guid.Empty, false, "unknown", "License is restricted; emergency unlock-all is disabled.", [])], 0, 1);
        var doorIds = await _dbContext.Doors.AsNoTracking()
            .OrderBy(door => door.Name)
            .Select(door => door.Id)
            .ToListAsync(cancellationToken);

        var results = new List<DoorOperationResult>(doorIds.Count);
        foreach (var doorId in doorIds)
        {
            var result = await OperateDoorAsync(doorId, unlock: true, cancellationToken, reason);
            if (result.IsSuccess && result.Value is not null)
            {
                results.Add(result.Value);
            }
            else
            {
                results.Add(new DoorOperationResult(
                    doorId,
                    false,
                    "unknown",
                    result.Error ?? "Door operation failed.",
                    []));
            }
        }

        return new DoorUnlockAllResult(
            results,
            results.Count(result => result.Succeeded),
            results.Count(result => !result.Succeeded));
    }

    private async Task<Result<DoorOperationResult>> OperateDoorAsync(
        Guid doorId,
        bool unlock,
        CancellationToken cancellationToken,
        string? reason)
    {
        var enforcement = await _license.GetAsync(cancellationToken);
        if (!enforcement.AllowDoorControl)
            return Result<DoorOperationResult>.Fail("License is restricted; remote door control is disabled.", "LICENSE_RESTRICTED");
        if (LastOperations.TryGetValue(doorId, out var lastOperation) && DateTimeOffset.UtcNow - lastOperation < TimeSpan.FromSeconds(5))
            return Result<DoorOperationResult>.Fail("A door operation was just performed; wait 5 seconds before retrying.", "RATE_LIMITED");
        LastOperations[doorId] = DateTimeOffset.UtcNow;
        var door = await _dbContext.Doors
            .Include(candidate => candidate.DeviceLinks)
            .SingleOrDefaultAsync(candidate => candidate.Id == doorId, cancellationToken);
        if (door is null)
        {
            return Result<DoorOperationResult>.Fail("Door was not found.", "NOT_FOUND");
        }

        var action = unlock ? "unlock" : "lock";
        _logger.LogInformation("Door {Action} requested for door {DoorId}", action, doorId);
        var targets = await LoadTargetsAsync(door.DeviceLinks, cancellationToken);

        if (targets.Count == 0)
        {
            var noDevices = new DoorOperationResult(
                door.Id,
                false,
                door.Status,
                "No devices are linked to this door.",
                []);
            await RecordDoorOperationAsync(action, door.Id, noDevices, cancellationToken, reason);
            return Result<DoorOperationResult>.Ok(noDevices);
        }

        var connections = await Task.WhenAll(
            targets.Select(target => CheckConnectivityAsync(target, cancellationToken)));
        if (connections.Any(status => !status.Connected))
        {
            var connectivityFailure = new DoorOperationResult(
                door.Id,
                false,
                door.Status,
                "The operation was not sent because one or more linked devices are unavailable.",
                connections.Select(status => new DoorDeviceOperationDto(
                    status.DeviceId,
                    false,
                    status.Message)).ToArray(),
                targets.All(target => target.Driver is not null));
            await RecordDoorOperationAsync(action, door.Id, connectivityFailure, cancellationToken, reason);
            return Result<DoorOperationResult>.Ok(connectivityFailure);
        }

        var operationResults = new List<DoorDeviceOperationDto>(targets.Count);
        var allSupported = true;
        foreach (var target in targets)
        {
            try
            {
                if (!target.Driver!.Capabilities.HasFlag(AttendanceSystem.Application.DTOs.Devices.DeviceCapability.DoorControl))
                {
                    operationResults.Add(new DoorDeviceOperationDto(target.DeviceId, false, "Device does not support remote door control."));
                    allSupported = false;
                    continue;
                }
                var result = unlock
                    ? await target.Driver!.UnlockAsync(target.Connection!, 0, 5, cancellationToken)
                    : await target.Driver!.LockAsync(target.Connection!, 0, cancellationToken);
                allSupported &= result.IsSupported;
                operationResults.Add(new DoorDeviceOperationDto(
                    target.DeviceId,
                    result.Succeeded,
                    result.Message));
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                _logger.LogError(exception, "Door {Action} failed on linked device {DeviceId}", action, target.DeviceId);
                operationResults.Add(new DoorDeviceOperationDto(
                    target.DeviceId,
                    false,
                    "The device operation failed."));
            }
        }

        var succeeded = operationResults.All(result => result.Succeeded);
        if (succeeded)
        {
            door.Status = unlock ? "unlocked" : "locked";
            _dbContext.OutboxEvents.Add(OutboxEventFactory.Create("DoorStatusChanged", eventId => new { doorId = door.Id, status = door.Status, eventId }));
            await _dbContext.SaveChangesAsync(cancellationToken);
        }

        var operation = new DoorOperationResult(
            door.Id,
            succeeded,
            door.Status,
            succeeded
                ? $"Door {action} completed on all linked devices."
                : $"Door {action} did not complete on all linked devices.",
            operationResults,
            allSupported);
        await RecordDoorOperationAsync(action, door.Id, operation, cancellationToken, reason);
        _logger.LogInformation(
            "Door {Action} for door {DoorId} completed with Succeeded={Succeeded}",
            action,
            doorId,
            succeeded);
        return Result<DoorOperationResult>.Ok(operation);
    }

    private async Task<List<DeviceTarget>> LoadTargetsAsync(
        ICollection<AppDoorDevice> links,
        CancellationToken cancellationToken)
    {
        var deviceIds = links.Select(link => link.DeviceId).ToArray();
        var devices = await _dbContext.Devices.AsNoTracking()
            .Where(device => deviceIds.Contains(device.Id))
            .ToDictionaryAsync(device => device.Id, cancellationToken);

        var targets = new List<DeviceTarget>(links.Count);
        foreach (var link in links)
        {
            if (!devices.TryGetValue(link.DeviceId, out var device))
            {
                targets.Add(new DeviceTarget(link.DeviceId, null, null, "Linked device record was not found."));
                continue;
            }

            try
            {
                var connection = _credentials.Connection(device);
                targets.Add(new DeviceTarget(
                    device.Id,
                    _driverFactory.Create(device.Brand),
                    connection,
                    null));
            }
            catch (InvalidOperationException exception)
            {
                _logger.LogWarning("Device {DeviceId} credentials are unavailable: {Reason}", device.Id, exception.Message);
                targets.Add(new DeviceTarget(device.Id, null, null, "Device credentials could not be decrypted; re-enter them."));
            }
            catch (NotSupportedException exception)
            {
                _logger.LogWarning("Device {DeviceId} uses an unsupported brand: {Reason}", device.Id, exception.Message);
                targets.Add(new DeviceTarget(device.Id, null, null, "Device brand is not supported."));
            }
        }

        return targets;
    }

    private async Task<DoorDeviceStatusDto> CheckConnectivityAsync(
        DeviceTarget target,
        CancellationToken cancellationToken)
    {
        if (target.Driver is null || target.Connection is null)
        {
            return new DoorDeviceStatusDto(target.DeviceId, false, target.Error ?? "Device is unavailable.");
        }

        try
        {
            var check = await target.Driver.TestConnectionAsync(target.Connection, cancellationToken);
            return new DoorDeviceStatusDto(target.DeviceId, check.Connected, check.Message);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Connectivity check failed for device {DeviceId}", target.DeviceId);
            return new DoorDeviceStatusDto(target.DeviceId, false, "Device connectivity check failed.");
        }
    }

    private async Task RecordDoorOperationAsync(
        string action,
        Guid doorId,
        DoorOperationResult operation,
        CancellationToken cancellationToken,
        string? reason = null)
    {
        try
        {
            await _auditService.LogAsync(
                $"door.{action}",
                "Door",
                doorId,
                new { operation.Succeeded, operation.Message, reason },
                cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Failed to record audit entry for door {Action} on {DoorId}", action, doorId);
        }
    }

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

    private sealed record DeviceTarget(
        Guid DeviceId,
        IDeviceDriver? Driver,
        DeviceConnection? Connection,
        string? Error);

    private static DoorDto ToDto(AppDoor door)
        => new(
            door.Id,
            door.Name,
            door.LockType,
            door.Status,
            door.DeviceLinks.Select(link => link.DeviceId).ToArray());
}
