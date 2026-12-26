using AttendanceSystem.Application.Settings;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AttendanceSystem.Api.Controllers;

[ApiController]
[Authorize(Policy = "AdminOnly")]
[Route("api/v1/settings")]
public sealed class SettingsController(ISystemSettingsService settings) : ControllerBase
{
    /// <summary>Returns validated installation settings. Contains no secrets: connection strings, JWT keys and device credentials are never stored here.</summary>
    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken cancellationToken) => Ok(await settings.GetAsync(cancellationToken));

    [HttpPut, Authorize(Policy = "AdminOnly")]
    public async Task<IActionResult> Save(SaveSystemSettingsRequest request, CancellationToken cancellationToken)
    {
        try { return Ok(await settings.SaveAsync(request, cancellationToken)); }
        catch (ArgumentException exception)
        {
            return BadRequest(new ProblemDetails { Status = 400, Title = "Invalid settings", Detail = exception.Message });
        }
    }
}
