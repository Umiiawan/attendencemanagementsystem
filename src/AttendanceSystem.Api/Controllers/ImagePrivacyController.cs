using AttendanceSystem.Application.DTOs.Images;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AttendanceSystem.Api.Controllers;

[ApiController]
[Authorize(Policy = "AdminOnly")]
[Route("api/v1/image-privacy")]
public sealed class ImagePrivacyController(
    IImagePrivacySettingsService settings,
    IAttendanceSnapshotService snapshots) : ControllerBase
{
    [HttpGet("settings")]
    public async Task<IActionResult> GetSettings(CancellationToken cancellationToken)
        => Ok(await settings.GetAsync(cancellationToken));

    [HttpPut("settings")]
    public async Task<IActionResult> SaveSettings([FromBody] SaveImagePrivacySettingsRequest request, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid) return ValidationProblem(ModelState);
        return Ok(await settings.SaveAsync(request, cancellationToken));
    }

    [HttpDelete("snapshots/{id:guid}")]
    public async Task<IActionResult> DeleteSnapshot(Guid id, CancellationToken cancellationToken)
    {
        var userId = Guid.TryParse(User.FindFirst("sub")?.Value, out var parsed) ? parsed : (Guid?)null;
        return await snapshots.DeleteAsync(id, userId, cancellationToken) ? NoContent() : NotFound();
    }
}
