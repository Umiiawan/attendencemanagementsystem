using System.ComponentModel.DataAnnotations;
using AttendanceSystem.Application.Common;
using AttendanceSystem.Application.DTOs.Employees;
using AttendanceSystem.Application.Services;
using AttendanceSystem.Application.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AttendanceSystem.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/v1/employees")]
public sealed class EmployeesController : ControllerBase
{
    private readonly IEmployeeService _employeeService;

    public EmployeesController(IEmployeeService employeeService)
        => _employeeService = employeeService;

    [HttpGet, Authorize(Policy = PermissionPolicies.EmployeesView)]
    [ProducesResponseType<PagedResult<EmployeeDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> List(
        [FromQuery, Range(1, int.MaxValue)] int page = 1,
        [FromQuery, Range(1, 100)] int pageSize = 25,
        [FromQuery] Guid? dept = null,
        [FromQuery, StringLength(20)] string? status = null,
        [FromQuery] Guid? accessLevel = null,
        [FromQuery, StringLength(100)] string? search = null,
        [FromQuery, RegularExpression("^(name|name-desc|code)$")] string sort = "name",
        CancellationToken cancellationToken = default)
    {
        var employees = await _employeeService.ListAsync(
            page,
            pageSize,
            dept,
            status,
            accessLevel,
            search,
            cancellationToken, sort);
        return Ok(employees);
    }

    [HttpGet("{id:guid}"), Authorize(Policy = PermissionPolicies.EmployeesView)]
    [ProducesResponseType<EmployeeDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Get(Guid id, CancellationToken cancellationToken)
    {
        var employee = await _employeeService.GetAsync(id, cancellationToken);
        return employee is null ? NotFound() : Ok(employee);
    }

    [HttpPost, Authorize(Policy = PermissionPolicies.EmployeesCreate)]
    [ProducesResponseType<EmployeeDto>(StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Create(
        [FromBody] CreateEmployeeRequest request,
        CancellationToken cancellationToken)
    {
        var result = await _employeeService.CreateAsync(request, cancellationToken);
        if (!result.IsSuccess)
        {
            return EmployeeError(result.Error, result.ErrorCode);
        }

        return CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value);
    }

    [HttpPut("{id:guid}"), Authorize(Policy = PermissionPolicies.EmployeesEdit)]
    [ProducesResponseType<EmployeeDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Update(
        Guid id,
        [FromBody] UpdateEmployeeRequest request,
        CancellationToken cancellationToken)
    {
        var result = await _employeeService.UpdateAsync(id, request, cancellationToken);
        return result.IsSuccess
            ? Ok(result.Value)
            : EmployeeError(result.Error, result.ErrorCode);
    }

    [HttpDelete("{id:guid}"), Authorize(Policy = PermissionPolicies.EmployeesDelete)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken)
    {
        var result = await _employeeService.DeleteAsync(id, cancellationToken);
        return result.IsSuccess
            ? NoContent()
            : EmployeeError(result.Error, result.ErrorCode);
    }

    [HttpPost("{id:guid}/credentials"), Authorize(Policy = PermissionPolicies.EmployeesCredentials)]
    [ProducesResponseType<EmployeeCredentialDto>(StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> AddCredential(
        Guid id,
        [FromBody] AddEmployeeCredentialRequest request,
        CancellationToken cancellationToken)
    {
        var result = await _employeeService.AddCredentialAsync(id, request, cancellationToken);
        return result.IsSuccess
            ? StatusCode(StatusCodes.Status201Created, result.Value)
            : EmployeeError(result.Error, result.ErrorCode);
    }

    [HttpGet("{id:guid}/credentials"), Authorize(Policy = PermissionPolicies.EmployeesCredentials)]
    public async Task<IActionResult> ListCredentials(Guid id, CancellationToken cancellationToken)
    {
        var employee = await _employeeService.GetAsync(id, cancellationToken);
        return employee is null ? NotFound() : Ok(await _employeeService.ListCredentialsAsync(id, cancellationToken));
    }

    [HttpDelete("{id:guid}/credentials/{credentialId:guid}"), Authorize(Policy = PermissionPolicies.EmployeesCredentials)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> RemoveCredential(
        Guid id,
        Guid credentialId,
        CancellationToken cancellationToken)
    {
        var result = await _employeeService.RemoveCredentialAsync(id, credentialId, cancellationToken);
        return result.IsSuccess
            ? NoContent()
            : EmployeeError(result.Error, result.ErrorCode);
    }

    [HttpPost("{id:guid}/credentials/{credentialId:guid}/enroll"), Authorize(Policy = PermissionPolicies.EmployeesCredentials)]
    [ProducesResponseType<CredentialEnrollmentResult>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status501NotImplemented)]
    [ProducesResponseType(StatusCodes.Status502BadGateway)]
    public async Task<IActionResult> EnrollCredential(
        Guid id,
        Guid credentialId,
        CancellationToken cancellationToken)
    {
        var result = await _employeeService.EnrollCredentialAsync(id, credentialId, cancellationToken);
        if (!result.IsSuccess)
        {
            return EmployeeError(result.Error, result.ErrorCode);
        }

        var enrollment = result.Value!;
        if (!enrollment.Succeeded)
        {
            return StatusCode(
                enrollment.IsSupported ? StatusCodes.Status502BadGateway : StatusCodes.Status501NotImplemented,
                enrollment);
        }

        return Ok(enrollment);
    }

    [HttpPost("{id:guid}/access-level"), Authorize(Policy = "AdminOnly")]
    public async Task<IActionResult> AssignAccessLevel(Guid id, [FromBody] AssignAccessLevelRequest request, CancellationToken cancellationToken)
    {
        var result = await _employeeService.AssignAccessLevelAsync(id, request, cancellationToken);
        return result.IsSuccess ? Ok(result.Value) : EmployeeError(result.Error, result.ErrorCode);
    }

    [HttpGet("{id:guid}/overrides"), Authorize(Policy = "AdminOnly")]
    public async Task<IActionResult> ListOverrides(Guid id, CancellationToken cancellationToken)
        => Ok(await _employeeService.ListOverridesAsync(id, cancellationToken));

    [HttpPost("{id:guid}/overrides"), Authorize(Policy = "AdminOnly")]
    public async Task<IActionResult> AddOverride(Guid id, [FromBody] CreateEmployeeOverrideRequest request, CancellationToken cancellationToken)
    {
        var result = await _employeeService.AddOverrideAsync(id, request, cancellationToken);
        return result.IsSuccess ? StatusCode(StatusCodes.Status201Created, new { id = result.Value }) : EmployeeError(result.Error, result.ErrorCode);
    }

    [HttpDelete("{id:guid}/overrides/{overrideId:guid}"), Authorize(Policy = "AdminOnly")]
    public async Task<IActionResult> RemoveOverride(Guid id, Guid overrideId, CancellationToken cancellationToken)
    {
        var result = await _employeeService.RemoveOverrideAsync(id, overrideId, cancellationToken);
        return result.IsSuccess ? NoContent() : EmployeeError(result.Error, result.ErrorCode);
    }

    [HttpPost("{id:guid}/sync"), Authorize(Policy = "AdminOnly")]
    public async Task<IActionResult> Sync(Guid id, CancellationToken cancellationToken)
    {
        var result = await _employeeService.SyncAsync(id, cancellationToken);
        if (!result.IsSuccess) return EmployeeError(result.Error, result.ErrorCode);
        var sync = result.Value!;
        if (sync.Devices.Any(x => !x.IsSupported)) return StatusCode(StatusCodes.Status501NotImplemented, sync);
        if (!sync.Succeeded) return StatusCode(StatusCodes.Status502BadGateway, sync);
        return Ok(sync);
    }

    [HttpPost("{id:guid}/photo"), Authorize(Policy = PermissionPolicies.EmployeesEdit)]
    [ProducesResponseType<EmployeePhotoDto>(StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413PayloadTooLarge)]
    public async Task<IActionResult> UploadPhoto(
        Guid id,
        [FromForm] IFormFile file,
        CancellationToken cancellationToken)
    {
        if (file is null || file.Length == 0)
            return BadRequest(new ProblemDetails { Status = 400, Title = "No file provided", Detail = "A photo file is required." });

        if (file.Length > 5 * 1024 * 1024)
            return StatusCode(StatusCodes.Status413PayloadTooLarge, new ProblemDetails { Status = 413, Title = "File too large", Detail = "Maximum file size is 5 MB." });

        var allowedTypes = new[] { "image/jpeg", "image/png", "image/webp" };
        if (!allowedTypes.Contains(file.ContentType.ToLowerInvariant()))
            return BadRequest(new ProblemDetails { Status = 400, Title = "Invalid file type", Detail = "Only JPEG, PNG, and WebP images are allowed." });

        using var stream = file.OpenReadStream();
        var result = await _employeeService.UploadPhotoAsync(id, stream, file.ContentType, cancellationToken);
        return result.IsSuccess
            ? CreatedAtAction(nameof(Get), new { id }, result.Value)
            : EmployeeError(result.Error, result.ErrorCode);
    }

    [HttpGet("{id:guid}/photo/{*storageKey}"), Authorize(Policy = PermissionPolicies.EmployeePhotoRead)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetPhoto(Guid id, string storageKey, CancellationToken cancellationToken)
    {
        var employee = await _employeeService.GetAsync(id, cancellationToken);
        if (employee is null) return NotFound();

        if (string.IsNullOrWhiteSpace(employee.PhotoUrl) || !string.Equals(employee.PhotoUrl, $"/api/v1/employees/{id}/photo/{storageKey}", StringComparison.Ordinal))
            return NotFound();

        var result = await _employeeService.GetPhotoAsync(id, cancellationToken);
        if (!result.IsSuccess || result.Value is null) return NotFound();

        var contentType = employee.PhotoContentType ?? "application/octet-stream";
        Response.Headers.CacheControl = "no-store";
        Response.Headers.XContentTypeOptions = "nosniff";
        return File(result.Value, contentType, enableRangeProcessing: true);
    }

    [HttpDelete("{id:guid}/photo"), Authorize(Policy = PermissionPolicies.EmployeesEdit)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DeletePhoto(Guid id, CancellationToken cancellationToken)
    {
        var result = await _employeeService.DeletePhotoAsync(id, cancellationToken);
        return result.IsSuccess ? NoContent() : EmployeeError(result.Error, result.ErrorCode);
    }

    [HttpDelete("{id:guid}/photo/remove"), Authorize(Policy = PermissionPolicies.EmployeesEdit)]
    [ProducesResponseType<EmployeeDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> RemovePhoto(Guid id, CancellationToken cancellationToken)
    {
        var result = await _employeeService.RemovePhotoAsync(id, cancellationToken);
        return result.IsSuccess ? Ok(result.Value) : EmployeeError(result.Error, result.ErrorCode);
    }

    private IActionResult EmployeeError(string? message, string? errorCode)
    {
        var statusCode = errorCode switch
        {
            "NOT_FOUND" or "NOT_FOUND_EMPLOYEE" or "NOT_FOUND_DEVICE" or "NOT_FOUND_CREDENTIAL" or "NOT_FOUND_DOOR" or "NOT_FOUND_OVERRIDE" => StatusCodes.Status404NotFound,
            "DUPLICATE_EMPLOYEE_CODE" => StatusCodes.Status409Conflict,
            "DUPLICATE_CREDENTIAL" or "EMPLOYEE_INACTIVE" => StatusCodes.Status409Conflict,
            "UPLOAD_FAILED" or "DELETE_FAILED" => StatusCodes.Status400BadRequest,
            "RETRIEVAL_FAILED" or "NOT_FOUND" => StatusCodes.Status404NotFound,
            _ => StatusCodes.Status400BadRequest
        };
        return StatusCode(statusCode, new ProblemDetails
        {
            Status = statusCode,
            Title = statusCode switch
            {
                StatusCodes.Status404NotFound => "Employee not found",
                StatusCodes.Status409Conflict => errorCode == "DUPLICATE_CREDENTIAL"
                    ? "Credential conflict"
                    : "Employee conflict",
                _ => "Invalid employee request"
            },
            Detail = message
        });
    }
}
