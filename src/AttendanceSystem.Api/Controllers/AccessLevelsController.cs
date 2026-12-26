using AttendanceSystem.Application.DTOs.AccessLevels;
using AttendanceSystem.Application.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AttendanceSystem.Api.Controllers;

[ApiController]
[Authorize(Policy = "AdminOnly")]
[Route("api/v1/access-levels")]
public sealed class AccessLevelsController(IAccessLevelService accessLevels) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List(CancellationToken cancellationToken) => Ok(await accessLevels.ListAsync(cancellationToken));

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id, CancellationToken cancellationToken)
    {
        var item = await accessLevels.GetAsync(id, cancellationToken);
        return item is null ? NotFound() : Ok(item);
    }

    [HttpPost]
    [Authorize(Policy = "AdminOnly")]
    public async Task<IActionResult> Create([FromBody] SaveAccessLevelRequest request, CancellationToken cancellationToken)
    {
        var result = await accessLevels.CreateAsync(request, cancellationToken);
        return result.IsSuccess ? CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value) : Error(result.Error, result.ErrorCode);
    }

    [HttpPut("{id:guid}")]
    [Authorize(Policy = "AdminOnly")]
    public async Task<IActionResult> Update(Guid id, [FromBody] SaveAccessLevelRequest request, CancellationToken cancellationToken)
    {
        var result = await accessLevels.UpdateAsync(id, request, cancellationToken);
        return result.IsSuccess ? Ok(result.Value) : Error(result.Error, result.ErrorCode);
    }

    [HttpDelete("{id:guid}")]
    [Authorize(Policy = "AdminOnly")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken)
    {
        var result = await accessLevels.DeleteAsync(id, cancellationToken);
        return result.IsSuccess ? NoContent() : Error(result.Error, result.ErrorCode);
    }

    [HttpPost("{id:guid}/doors")]
    [Authorize(Policy = "AdminOnly")]
    public async Task<IActionResult> AddDoor(Guid id, [FromBody] AccessLevelDoorRequest request, CancellationToken cancellationToken)
    {
        var result = await accessLevels.AddDoorAsync(id, request.DoorId, cancellationToken);
        return result.IsSuccess ? Ok(result.Value) : Error(result.Error, result.ErrorCode);
    }

    [HttpDelete("{id:guid}/doors/{doorId:guid}")]
    [Authorize(Policy = "AdminOnly")]
    public async Task<IActionResult> RemoveDoor(Guid id, Guid doorId, CancellationToken cancellationToken)
    {
        var result = await accessLevels.RemoveDoorAsync(id, doorId, cancellationToken);
        return result.IsSuccess ? NoContent() : Error(result.Error, result.ErrorCode);
    }

    [HttpPost("{id:guid}/apply")]
    [Authorize(Policy = "AdminOnly")]
    public async Task<IActionResult> Apply(Guid id, [FromBody] ApplyAccessLevelRequest request, CancellationToken cancellationToken)
    {
        var result = await accessLevels.ApplyAsync(id, request, cancellationToken);
        return result.IsSuccess ? Ok(new { accessLevelId = id, employeesUpdated = result.Value }) : Error(result.Error, result.ErrorCode);
    }

    private IActionResult Error(string? message, string? code)
    {
        var status = code switch
        {
            "NOT_FOUND" or "NOT_FOUND_DOOR" or "NOT_FOUND_EMPLOYEE" or "NOT_FOUND_LINK" => StatusCodes.Status404NotFound,
            "IN_USE" or "DUPLICATE" => StatusCodes.Status409Conflict,
            _ => StatusCodes.Status400BadRequest
        };
        return StatusCode(status, new ProblemDetails { Status = status, Title = code switch { "NOT_FOUND_DOOR" => "Door not found", "NOT_FOUND_EMPLOYEE" => "Employee not found", "IN_USE" => "Access level is in use", "DUPLICATE" => "Access level conflict", _ => "Invalid access level request" }, Detail = message });
    }
}
