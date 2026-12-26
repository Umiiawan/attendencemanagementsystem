using AttendanceSystem.Application.Common;
using AttendanceSystem.Application.DTOs.MasterData;
using AttendanceSystem.Application.Services;
using AttendanceSystem.Application.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AttendanceSystem.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/v1/shifts")]
public sealed class ShiftsController(IShiftService service) : ControllerBase
{
    [HttpGet, Authorize(Policy = PermissionPolicies.ShiftsView)]
    public async Task<ActionResult<IReadOnlyList<ShiftDto>>> List([FromQuery] bool? active, CancellationToken cancellationToken)
        => Ok(await service.ListAsync(active, cancellationToken));

    [HttpGet("{id:guid}"), Authorize(Policy = PermissionPolicies.ShiftsView)]
    public async Task<IActionResult> Get(Guid id, CancellationToken cancellationToken)
    {
        var item = await service.GetAsync(id, cancellationToken);
        return item is null ? NotFound() : Ok(item);
    }

    [HttpPost, Authorize(Policy = PermissionPolicies.ShiftsCreate)]
    public async Task<IActionResult> Create(SaveShiftRequest request, CancellationToken cancellationToken)
    {
        var result = await service.CreateAsync(request, cancellationToken);
        return result.IsSuccess ? CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value) : Error(result);
    }

    [HttpPut("{id:guid}"), Authorize(Policy = PermissionPolicies.ShiftsEdit)]
    public async Task<IActionResult> Update(Guid id, SaveShiftRequest request, CancellationToken cancellationToken)
    {
        var result = await service.UpdateAsync(id, request, cancellationToken);
        return result.IsSuccess ? Ok(result.Value) : Error(result);
    }

    [HttpDelete("{id:guid}"), Authorize(Policy = PermissionPolicies.ShiftsDelete)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken)
    {
        var result = await service.DeleteAsync(id, cancellationToken);
        return result.IsSuccess ? NoContent() : Error(result.Error, result.ErrorCode);
    }

    private IActionResult Error<T>(Result<T> result) => Error(result.Error, result.ErrorCode);

    private IActionResult Error(string? message, string? code)
    {
        var status = code switch
        {
            "NOT_FOUND" => StatusCodes.Status404NotFound,
            "DUPLICATE" => StatusCodes.Status409Conflict,
            "IN_USE" => StatusCodes.Status409Conflict,
            _ => StatusCodes.Status400BadRequest
        };
        return StatusCode(status, new ProblemDetails { Status = status, Title = code ?? "Invalid shift request", Detail = message });
    }
}
