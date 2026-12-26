using System.ComponentModel.DataAnnotations;
using AttendanceSystem.Application.DTOs.Devices;
using AttendanceSystem.Application.Services;
using AttendanceSystem.Application.Security;
using AttendanceSystem.Infrastructure.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AttendanceSystem.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/v1/devices")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class DevicesController(IDeviceService devices, EmployeeDeviceSyncService employeeSync) : ControllerBase
{
    [HttpGet, Authorize(Policy = PermissionPolicies.DeviceRead)]
    public async Task<IActionResult> List([FromQuery, Range(1, int.MaxValue)] int page = 1,
        [FromQuery, Range(1, 100)] int pageSize = 25, [FromQuery, StringLength(50)] string? brand = null,
        [FromQuery, StringLength(20)] string? status = null, [FromQuery, StringLength(100)] string? search = null,
        CancellationToken cancellationToken = default)
        => Ok(await devices.ListAsync(page, pageSize, brand, status, search, cancellationToken));

    [HttpGet("{id:guid}"), Authorize(Policy = PermissionPolicies.DeviceRead)]
    public async Task<IActionResult> Get(Guid id, CancellationToken cancellationToken)
    {
        var device = await devices.GetAsync(id, cancellationToken);
        return device is null ? NotFound() : Ok(device);
    }

    [HttpPost, Authorize(Policy = "AdminOnly")]
    public async Task<IActionResult> Create(CreateDeviceRequest request, CancellationToken cancellationToken)
    {
        var result = await devices.CreateAsync(request, cancellationToken);
        return result.IsSuccess ? CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value) : Fail(result.Error, result.ErrorCode);
    }

    [HttpPut("{id:guid}"), Authorize(Policy = "AdminOnly")]
    public async Task<IActionResult> Update(Guid id, UpdateDeviceRequest request, CancellationToken cancellationToken)
    {
        var result = await devices.UpdateAsync(id, request, cancellationToken);
        return result.IsSuccess ? Ok(result.Value) : Fail(result.Error, result.ErrorCode);
    }

    [HttpDelete("{id:guid}"), Authorize(Policy = "AdminOnly")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken)
    {
        var result = await devices.DeleteAsync(id, cancellationToken);
        return result.IsSuccess ? NoContent() : Fail(result.Error, result.ErrorCode);
    }

    [HttpPost("{id:guid}/test-connection"), Authorize(Policy = "AdminOnly")]
    public async Task<IActionResult> TestConnection(Guid id, CancellationToken cancellationToken)
    {
        var result = await devices.TestConnectionAsync(id, cancellationToken);
        return result.IsSuccess ? Ok(result.Value) : Fail(result.Error, result.ErrorCode);
    }

    [HttpGet("{id:guid}/diagnostics"), Authorize(Policy = "AdminOnly")]
    public async Task<IActionResult> Diagnostics(Guid id, CancellationToken cancellationToken)
    {
        var result = await devices.DiagnosticsAsync(id, cancellationToken);
        return result.IsSuccess ? Ok(result.Value) : Fail(result.Error, result.ErrorCode);
    }

    [HttpPut("{id:guid}/credentials"), Authorize(Policy = "AdminOnly")]
    public async Task<IActionResult> UpdateCredentials(Guid id, DeviceCredentialsRequest request, CancellationToken cancellationToken)
    {
        var result = await devices.UpdateCredentialsAsync(id, request, cancellationToken);
        return result.IsSuccess ? Ok(result.Value) : Fail(result.Error, result.ErrorCode);
    }

    [HttpPost("{id:guid}/enabled"), Authorize(Policy = "AdminOnly")]
    public async Task<IActionResult> SetEnabled(Guid id, SetDeviceEnabledRequest request, CancellationToken cancellationToken)
    {
        var result = await devices.SetEnabledAsync(id, request.Enabled, cancellationToken);
        return result.IsSuccess ? Ok(result.Value) : Fail(result.Error, result.ErrorCode);
    }

    [HttpPost("{id:guid}/sync"), Authorize(Policy = PermissionPolicies.DevicesSync)]
    public async Task<IActionResult> Sync(Guid id, [FromBody] DeviceSyncRequest? request, CancellationToken cancellationToken)
    {
        if (request is not { Confirm: true } || string.IsNullOrWhiteSpace(request.Reason))
            return BadRequestProblem("Confirmation required", "Manual synchronization requires confirm=true and a reason.");
        var result = await devices.SyncNowAsync(id, cancellationToken);
        return result.IsSuccess ? Ok(result.Value) : Fail(result.Error, result.ErrorCode);
    }

    [HttpGet("{id:guid}/sync-status"), Authorize(Policy = PermissionPolicies.DeviceRead)]
    public async Task<IActionResult> SyncStatus(Guid id, CancellationToken cancellationToken)
    {
        var status = await devices.SyncStatusAsync(id, cancellationToken);
        return status is null ? NotFound() : Ok(status);
    }

    /// <summary>Legacy route kept for backward compatibility; performs a manual synchronization.</summary>
    [HttpPost("{id:guid}/sync-legacy"), Authorize(Policy = PermissionPolicies.DevicesSync)]
    public async Task<IActionResult> SyncLegacy(Guid id, CancellationToken cancellationToken)
    {
        var result = await devices.SyncAsync(id, cancellationToken);
        return result.IsSuccess ? Ok(result.Value) : Fail(result.Error, result.ErrorCode);
    }

    [HttpPost("{id:guid}/unlock"), Authorize(Policy = "AdminOnly")]
    public async Task<IActionResult> Unlock(Guid id, DeviceDoorCommandRequest request, CancellationToken cancellationToken)
    {
        if (!request.Confirm || string.IsNullOrWhiteSpace(request.Reason))
            return BadRequestProblem("Confirmation required", "A device-door command requires confirm=true and a reason.");
        var result = await devices.UnlockAsync(id, new UnlockDeviceRequest { DoorIndex = request.DoorIndex, Seconds = request.Seconds }, cancellationToken);
        return result.IsSuccess ? Ok(result.Value) : Fail(result.Error, result.ErrorCode);
    }

    [HttpPost("{id:guid}/employees/sync"), Authorize(Policy = "AdminOnly")]
    public async Task<IActionResult> SyncEmployees(Guid id, DeviceEmployeeSyncRequest request, CancellationToken cancellationToken)
    {
        if (!request.Confirm || string.IsNullOrWhiteSpace(request.Reason))
            return BadRequestProblem("Confirmation required", "Employee synchronization requires confirm=true and a reason.");
        var result = await employeeSync.SyncAsync(request with { DeviceIds = [id] }, cancellationToken);
        return Ok(result);
    }

    public sealed record AttendanceIdentityMappingRequest([Required, StringLength(24)] string MachineUserId,
        [Required, StringLength(100)] string EmployeeCode, [StringLength(24)] string? ExpectedPreviousMachineUserId = null);

    [HttpPut("{id:guid}/employees/attendance-mapping"), Authorize(Policy = PermissionPolicies.DevicesMapping)]
    public async Task<IActionResult> MapAttendanceIdentity(Guid id, AttendanceIdentityMappingRequest request, CancellationToken cancellationToken)
    {
        var error = await employeeSync.MapAttendanceIdentityAsync(id, request.MachineUserId, request.EmployeeCode, cancellationToken, request.ExpectedPreviousMachineUserId);
        return error is null ? NoContent() : BadRequestProblem("Mapping not saved", error);
    }

    [HttpGet("{id:guid}/employees/sync-status"), Authorize(Policy = PermissionPolicies.DevicesMapping)]
    public async Task<IActionResult> EmployeeSyncStatus(Guid id, [FromQuery] Guid? employeeId, CancellationToken cancellationToken)
        => Ok(await employeeSync.StatusAsync(employeeId, id, cancellationToken));

    private IActionResult Fail(string? error, string? code)
    {
        var status = code switch
        {
            "NOT_FOUND" => StatusCodes.Status404NotFound,
            "DUPLICATE_DEVICE" => StatusCodes.Status409Conflict,
            "IN_USE" => StatusCodes.Status409Conflict,
            "UNSUPPORTED_BRAND" or "UNSUPPORTED_CAPABILITY" => StatusCodes.Status422UnprocessableEntity,
            "LICENSE_RESTRICTED" => StatusCodes.Status402PaymentRequired,
            "INVALID_CREDENTIALS" => StatusCodes.Status409Conflict,
            _ => StatusCodes.Status400BadRequest
        };
        return StatusCode(status, new ProblemDetails { Status = status, Title = code ?? "Device operation failed", Detail = error });
    }

    private IActionResult BadRequestProblem(string title, string detail)
        => BadRequest(new ProblemDetails { Status = 400, Title = title, Detail = detail });
}
