using AttendanceSystem.Application.DTOs.Doors;
using AttendanceSystem.Application.Common;
using AttendanceSystem.Application.Services;
using AttendanceSystem.Application.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AttendanceSystem.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/v1/doors")]
public sealed class DoorsController : ControllerBase
{
    private readonly IDoorService _doorService;

    public DoorsController(IDoorService doorService) => _doorService = doorService;

    [HttpGet, Authorize(Policy = PermissionPolicies.DoorRead)]
    [ProducesResponseType<IReadOnlyList<DoorDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> List(CancellationToken cancellationToken)
    {
        var doors = await _doorService.ListAsync(cancellationToken);
        return Ok(doors);
    }

    [HttpGet("{id:guid}"), Authorize(Policy = PermissionPolicies.DoorRead)]
    [ProducesResponseType<DoorDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Get(Guid id, CancellationToken cancellationToken)
    {
        var door = await _doorService.GetAsync(id, cancellationToken);
        return door is null ? NotFound() : Ok(door);
    }

    [HttpPost]
    [Authorize(Policy = "AdminOnly")]
    [ProducesResponseType<DoorDto>(StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> Create(
        [FromBody] CreateDoorRequest request,
        CancellationToken cancellationToken)
    {
        var result = await _doorService.CreateAsync(request, cancellationToken);
        return result.IsSuccess
            ? CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value)
            : DoorError(result.Error, result.ErrorCode);
    }

    [HttpPut("{id:guid}")]
    [Authorize(Policy = "AdminOnly")]
    [ProducesResponseType<DoorDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Update(
        Guid id,
        [FromBody] UpdateDoorRequest request,
        CancellationToken cancellationToken)
    {
        var result = await _doorService.UpdateAsync(id, request, cancellationToken);
        return result.IsSuccess
            ? Ok(result.Value)
            : DoorError(result.Error, result.ErrorCode);
    }

    [HttpDelete("{id:guid}")]
    [Authorize(Policy = "AdminOnly")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken)
    {
        var result = await _doorService.DeleteAsync(id, cancellationToken);
        return result.IsSuccess
            ? NoContent()
            : DoorError(result.Error, result.ErrorCode);
    }

    [HttpPost("{id:guid}/devices")]
    [Authorize(Policy = "AdminOnly")]
    [ProducesResponseType<DoorDeviceDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> LinkDevice(
        Guid id,
        [FromBody] LinkDeviceRequest request,
        CancellationToken cancellationToken)
    {
        var result = await _doorService.LinkDeviceAsync(id, request, cancellationToken);
        return result.IsSuccess
            ? Ok(result.Value)
            : DoorError(result.Error, result.ErrorCode);
    }

    [HttpDelete("{id:guid}/devices/{deviceId:guid}")]
    [Authorize(Policy = "AdminOnly")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UnlinkDevice(
        Guid id,
        Guid deviceId,
        CancellationToken cancellationToken)
    {
        var result = await _doorService.UnlinkDeviceAsync(id, deviceId, cancellationToken);
        return result.IsSuccess
            ? NoContent()
            : DoorError(result.Error, result.ErrorCode);
    }

    [HttpGet("{id:guid}/status"), Authorize(Policy = PermissionPolicies.DoorRead)]
    [ProducesResponseType<DoorStatusDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetStatus(Guid id, CancellationToken cancellationToken)
    {
        var result = await _doorService.GetStatusAsync(id, cancellationToken);
        return result.IsSuccess
            ? Ok(result.Value)
            : DoorError(result.Error, result.ErrorCode);
    }

    [HttpPost("{id:guid}/unlock")]
    [Authorize(Policy = "AdminOnly")]
    [ProducesResponseType<DoorOperationResult>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status502BadGateway)]
    [ProducesResponseType(StatusCodes.Status501NotImplemented)]
    public async Task<IActionResult> Unlock(Guid id, [FromBody] DoorOperationRequest? request, CancellationToken cancellationToken)
    {
        if (request is null || !request.Confirm || string.IsNullOrWhiteSpace(request.Reason))
            return BadRequestProblem("Confirmation required", "Unlocking a door requires confirm=true and a reason.");
        var result = await _doorService.UnlockAsync(id, request.Reason.Trim(), cancellationToken);
        return DoorOperationResponse(result);
    }

    [HttpPost("{id:guid}/lock")]
    [Authorize(Policy = "AdminOnly")]
    [ProducesResponseType<DoorOperationResult>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status502BadGateway)]
    [ProducesResponseType(StatusCodes.Status501NotImplemented)]
    public async Task<IActionResult> Lock(Guid id, [FromBody] DoorOperationRequest? request, CancellationToken cancellationToken)
    {
        if (request is null || !request.Confirm || string.IsNullOrWhiteSpace(request.Reason))
            return BadRequestProblem("Confirmation required", "Locking a door requires confirm=true and a reason.");
        var result = await _doorService.LockAsync(id, request.Reason.Trim(), cancellationToken);
        return DoorOperationResponse(result);
    }

    [HttpPost("unlock-all")]
    [Authorize(Policy = "AdminOnly")]
    [ProducesResponseType<DoorUnlockAllResult>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> UnlockAll([FromBody] DoorOperationRequest? request, CancellationToken cancellationToken)
    {
        if (request is null || !request.Confirm || string.IsNullOrWhiteSpace(request.Reason))
            return BadRequestProblem("Confirmation required", "Emergency unlock-all requires administrator confirmation and a reason.");
        var result = await _doorService.UnlockAllAsync(request.Reason.Trim(), cancellationToken);
        return Ok(result);
    }

    private IActionResult BadRequestProblem(string title, string detail)
        => BadRequest(new ProblemDetails { Status = 400, Title = title, Detail = detail });

    private IActionResult DoorError(string? message, string? errorCode)
    {
        var statusCode = errorCode == "NOT_FOUND"
            || errorCode is "NOT_FOUND_DOOR" or "NOT_FOUND_DEVICE" or "NOT_FOUND_LINK"
                ? StatusCodes.Status404NotFound
                : errorCode == "DUPLICATE_LINK"
                    ? StatusCodes.Status409Conflict
                    : StatusCodes.Status400BadRequest;
        return StatusCode(statusCode, new ProblemDetails
        {
            Status = statusCode,
            Title = statusCode switch
            {
                StatusCodes.Status404NotFound => "Door or device relationship not found",
                StatusCodes.Status409Conflict => "Door-device relationship already exists",
                _ => "Invalid door request"
            },
            Detail = message
        });
    }

    private IActionResult DoorOperationResponse(Result<DoorOperationResult> result)
    {
        if (!result.IsSuccess)
        {
            return DoorError(result.Error, result.ErrorCode);
        }

        var operation = result.Value!;
        if (!operation.Succeeded)
        {
            var statusCode = operation.IsSupported
                ? StatusCodes.Status502BadGateway
                : StatusCodes.Status501NotImplemented;
            return StatusCode(statusCode, operation);
        }

        return Ok(operation);
    }
}
