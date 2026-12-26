using AttendanceSystem.Application.Common;
using AttendanceSystem.Application.DTOs.MasterData;
using AttendanceSystem.Application.Services;
using AttendanceSystem.Application.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AttendanceSystem.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/v1/departments")]
public sealed class DepartmentsController(IDepartmentService service) : ControllerBase
{
    [HttpGet, Authorize(Policy = PermissionPolicies.DepartmentsView)]
    public async Task<ActionResult<PagedResult<DepartmentDto>>> List(
        [FromQuery, System.ComponentModel.DataAnnotations.Range(1, int.MaxValue)] int page = 1,
        [FromQuery, System.ComponentModel.DataAnnotations.Range(1, 100)] int pageSize = 25,
        [FromQuery, System.ComponentModel.DataAnnotations.StringLength(100)] string? search = null,
        [FromQuery] bool? active = null,
        CancellationToken cancellationToken = default)
        => Ok(await service.ListAsync(page, pageSize, search, active, cancellationToken));

    [HttpGet("{id:guid}"), Authorize(Policy = PermissionPolicies.DepartmentsView)]
    public async Task<IActionResult> Get(Guid id, CancellationToken cancellationToken)
    {
        var item = await service.GetAsync(id, cancellationToken);
        return item is null ? NotFound() : Ok(item);
    }

    [HttpPost, Authorize(Policy = PermissionPolicies.DepartmentsCreate)]
    public async Task<IActionResult> Create(SaveDepartmentRequest request, CancellationToken cancellationToken)
    {
        var result = await service.CreateAsync(request, cancellationToken);
        return result.IsSuccess ? CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value) : Error(result);
    }

    [HttpPut("{id:guid}"), Authorize(Policy = PermissionPolicies.DepartmentsEdit)]
    public async Task<IActionResult> Update(Guid id, SaveDepartmentRequest request, CancellationToken cancellationToken)
        => Respond(await service.UpdateAsync(id, request, cancellationToken));

    [HttpPost("{id:guid}/activate"), Authorize(Policy = PermissionPolicies.DepartmentsEdit)]
    public async Task<IActionResult> Activate(Guid id, CancellationToken cancellationToken)
        => Respond(await service.SetActiveAsync(id, true, cancellationToken));

    [HttpPost("{id:guid}/deactivate"), Authorize(Policy = PermissionPolicies.DepartmentsEdit)]
    public async Task<IActionResult> Deactivate(Guid id, CancellationToken cancellationToken)
        => Respond(await service.SetActiveAsync(id, false, cancellationToken));

    [HttpDelete("{id:guid}"), Authorize(Policy = PermissionPolicies.DepartmentsDelete)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken)
    {
        var result = await service.DeleteAsync(id, cancellationToken);
        return result.IsSuccess ? NoContent() : Error(result.Error, result.ErrorCode);
    }

    private IActionResult Respond<T>(Result<T> result) => result.IsSuccess ? Ok(result.Value) : Error(result.Error, result.ErrorCode);

    private IActionResult Error<T>(Result<T> result) => Error(result.Error, result.ErrorCode);

    private IActionResult Error(string? message, string? code)
    {
        var status = code switch
        {
            "NOT_FOUND" => StatusCodes.Status404NotFound,
            "DUPLICATE" => StatusCodes.Status409Conflict,
            "IN_USE" => StatusCodes.Status409Conflict,
            "NOT_FOUND_POLICY" => StatusCodes.Status400BadRequest,
            _ => StatusCodes.Status400BadRequest
        };
        return StatusCode(status, new ProblemDetails { Status = status, Title = code ?? "Invalid department request", Detail = message });
    }
}
