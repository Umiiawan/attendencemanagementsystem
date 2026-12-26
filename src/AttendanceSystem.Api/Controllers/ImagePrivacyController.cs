using AttendanceSystem.Application.DTOs.Images;
using AttendanceSystem.Application.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AttendanceSystem.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/v1/image-privacy")]
public sealed class ImagePrivacyController(
    IImagePrivacySettingsService settings,
    IAttendanceSnapshotService snapshots) : ControllerBase
{
    [HttpGet("settings"), Authorize(Policy = "AdminOnly")]
    public async Task<IActionResult> GetSettings(CancellationToken cancellationToken)
        => Ok(await settings.GetAsync(cancellationToken));

    [HttpPut("settings"), Authorize(Policy = "AdminOnly")]
    public async Task<IActionResult> SaveSettings([FromBody] SaveImagePrivacySettingsRequest request, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid) return ValidationProblem(ModelState);
        return Ok(await settings.SaveAsync(request, cancellationToken));
    }

    [HttpGet("snapshots/{id:guid}"), Authorize(Policy = PermissionPolicies.AttendanceSnapshotsView)]
    public async Task<IActionResult> GetSnapshot(Guid id, CancellationToken cancellationToken)
    {
        var stream = await snapshots.GetAsync(id, cancellationToken);
        if (stream is null) return NotFound();
        Response.Headers.CacheControl = "no-store";
        Response.Headers.XContentTypeOptions = "nosniff";
        return File(stream, "image/jpeg");
    }

    [HttpDelete("snapshots/{id:guid}"), Authorize(Policy = "AdminOnly")]
    public async Task<IActionResult> DeleteSnapshot(Guid id, CancellationToken cancellationToken)
    {
        var userId = Guid.TryParse(User.FindFirst("sub")?.Value, out var parsed) ? parsed : (Guid?)null;
        return await snapshots.DeleteAsync(id, userId, cancellationToken) ? NoContent() : NotFound();
    }
}
