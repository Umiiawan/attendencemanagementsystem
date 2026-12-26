using AttendanceSystem.Application.DTOs.Notifications;
using AttendanceSystem.Application.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AttendanceSystem.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/v1/notifications")]
public sealed class NotificationController(IDeviceNotificationService notifications) : ControllerBase
{
    [HttpGet, Authorize(Policy = PermissionPolicies.NotificationsView)]
    public async Task<IActionResult> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 25, [FromQuery] string? severity = null,
        [FromQuery] Guid? deviceId = null, [FromQuery] bool? unreadOnly = null, [FromQuery] string? category = null,
        CancellationToken cancellationToken = default)
    {
        var userId = CurrentUserId();
        if (userId is null) return Unauthorized();
        return Ok(await notifications.ListAsync(userId.Value, page, pageSize, severity, deviceId, unreadOnly, category, cancellationToken));
    }

    [HttpGet("unread-count"), Authorize(Policy = PermissionPolicies.NotificationsView)]
    public async Task<IActionResult> UnreadCount(CancellationToken cancellationToken)
    {
        var userId = CurrentUserId();
        if (userId is null) return Unauthorized();
        return Ok(new { count = await notifications.UnreadCountAsync(userId.Value, cancellationToken) });
    }

    [HttpPost("{id:guid}/read"), Authorize(Policy = PermissionPolicies.NotificationsView)]
    public async Task<IActionResult> MarkRead(Guid id, CancellationToken cancellationToken)
    {
        var userId = CurrentUserId();
        if (userId is null) return Unauthorized();
        return await notifications.MarkReadAsync(userId.Value, id, cancellationToken) ? NoContent() : NotFound();
    }

    [HttpPost("{id:guid}/acknowledge"), Authorize(Policy = "AdminOnly")]
    public async Task<IActionResult> Acknowledge(Guid id, CancellationToken cancellationToken)
    {
        var userId = CurrentUserId();
        if (userId is null) return Unauthorized();
        return await notifications.AcknowledgeAsync(userId.Value, id, cancellationToken) ? NoContent() : NotFound();
    }

    [HttpPost("read-all"), Authorize(Policy = PermissionPolicies.NotificationsView)]
    public async Task<IActionResult> MarkAllRead([FromQuery] string? severity, [FromQuery] Guid? deviceId, CancellationToken cancellationToken, [FromQuery] string? category = null)
    {
        var userId = CurrentUserId();
        if (userId is null) return Unauthorized();
        return Ok(new { marked = await notifications.MarkAllReadAsync(userId.Value, severity, deviceId, cancellationToken, category) });
    }

    private Guid? CurrentUserId()
        => Guid.TryParse(User.FindFirst("sub")?.Value, out var id) ? id : null;
}
