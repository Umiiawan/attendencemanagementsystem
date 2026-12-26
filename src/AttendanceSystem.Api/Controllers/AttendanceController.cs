using System.ComponentModel.DataAnnotations;
using AttendanceSystem.Application.Common;
using AttendanceSystem.Application.DTOs.Attendance;
using AttendanceSystem.Application.Services;
using AttendanceSystem.Application.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AttendanceSystem.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/v1/attendance")]
public sealed class AttendanceController(IAttendanceService attendanceService) : ControllerBase
{
    [HttpGet("daily")]
    [Authorize(Policy = PermissionPolicies.AttendanceDailyView)]
    public async Task<ActionResult<PagedResult<AttendanceDailyDto>>> Daily(
        [FromQuery, Required] DateOnly date, [FromQuery] Guid? dept = null, [FromQuery, StringLength(20)] string? status = null,
        [FromQuery] Guid? employeeId = null, [FromQuery, Range(1, int.MaxValue)] int page = 1,
        [FromQuery, Range(1, 100)] int pageSize = 25, CancellationToken cancellationToken = default)
    {
        if (!string.IsNullOrWhiteSpace(status) && !AttendanceStatus.IsValid(status))
            return BadRequest(new ProblemDetails { Status = 400, Title = "Unsupported attendance status", Detail = $"Status must be one of: {string.Join(", ", AttendanceStatus.All)}." });
        return Ok(await attendanceService.GetDailyAsync(date, dept, status, employeeId, page, pageSize, cancellationToken));
    }

    [HttpGet("dashboard")]
    [Authorize(Policy = PermissionPolicies.DashboardView)]
    public async Task<IActionResult> Dashboard([FromQuery, Required] DateOnly from, [FromQuery, Required] DateOnly to,
        CancellationToken cancellationToken)
    {
        if (to < from) return BadRequest(new ProblemDetails { Status = 400, Title = "Invalid date range", Detail = "To must be on or after From." });
        if (to.DayNumber - from.DayNumber > 366) return BadRequest(new ProblemDetails { Status = 400, Title = "Invalid date range", Detail = "Dashboard range is limited to 366 days." });
        return Ok(await attendanceService.GetDashboardAsync(from, to, cancellationToken));
    }

    [HttpGet("summaries/{employeeId:guid}/{date}")]
    [Authorize(Policy = PermissionPolicies.AttendanceDailyView)]
    public async Task<IActionResult> Summary(Guid employeeId, DateOnly date, CancellationToken cancellationToken)
    {
        var result = await attendanceService.GetSummaryAsync(employeeId, date, cancellationToken);
        return result is null ? NotFound() : Ok(result);
    }

    [HttpGet("logs")]
    [Authorize(Policy = PermissionPolicies.AttendanceLogsView)]
    public async Task<ActionResult<PagedResult<AttendanceLogDto>>> Logs(
        [FromQuery] DateOnly? date = null, [FromQuery] Guid? dept = null, [FromQuery, StringLength(20)] string? status = null,
        [FromQuery] Guid? employeeId = null, [FromQuery] Guid? deviceId = null, [FromQuery] Guid? logId = null,
        [FromQuery, Range(1, int.MaxValue)] int page = 1, [FromQuery, Range(1, 100)] int pageSize = 25,
        CancellationToken cancellationToken = default)
        => Ok(await attendanceService.GetLogsAsync(date, dept, status, employeeId, deviceId, page, pageSize, cancellationToken, logId));

    [HttpGet("monthly")]
    [Authorize(Policy = PermissionPolicies.AttendanceMonthlyView)]
    public async Task<ActionResult<AttendanceMonthlyDto>> Monthly([FromQuery, Range(2000, 2200)] int year,
        [FromQuery, Range(1, 12)] int month, [FromQuery] Guid? dept = null, [FromQuery] Guid? employeeId = null,
        CancellationToken cancellationToken = default)
        => Ok(await attendanceService.GetMonthlyAsync(year, month, dept, employeeId, cancellationToken));

    [HttpGet("employee/{employeeId:guid}/calendar")]
    [Authorize(Policy = PermissionPolicies.AttendanceDailyView)]
    public async Task<IActionResult> Calendar(Guid employeeId, [FromQuery, Range(2000, 2200)] int year,
        [FromQuery, Range(1, 12)] int month, CancellationToken cancellationToken = default)
    {
        var calendar = await attendanceService.GetCalendarAsync(employeeId, year, month, cancellationToken);
        return calendar is null ? NotFound() : Ok(calendar);
    }

    [HttpGet("quarantine")]
    [Authorize(Policy = PermissionPolicies.AttendanceQuarantineView)]
    public async Task<ActionResult<PagedResult<QuarantinedEventDto>>> Quarantine(
        [FromQuery, Range(1, int.MaxValue)] int page = 1, [FromQuery, Range(1, 100)] int pageSize = 25,
        CancellationToken cancellationToken = default)
        => Ok(await attendanceService.GetQuarantinedAsync(page, pageSize, cancellationToken));

    [HttpPost("quarantine/{id:guid}/map")]
    [Authorize(Policy = PermissionPolicies.AttendanceQuarantineManage)]
    public async Task<IActionResult> MapQuarantine(Guid id, QuarantineMapRequest request, CancellationToken cancellationToken)
    {
        var result = await attendanceService.MapQuarantinedAsync(id, request.EmployeeId, cancellationToken);
        return result.IsSuccess ? Ok(result.Value) : BadRequest(new ProblemDetails { Status = 400, Title = result.ErrorCode ?? "Mapping failed", Detail = result.Error });
    }

    [HttpPost("quarantine/reprocess")]
    [Authorize(Policy = PermissionPolicies.AttendanceQuarantineManage)]
    public async Task<IActionResult> ReprocessQuarantine(CancellationToken cancellationToken)
        => Ok(new { resolved = await attendanceService.ReprocessQuarantinedAsync(cancellationToken) });

    [HttpPost("recompute")]
    [Authorize(Policy = PermissionPolicies.AttendanceRecompute)]
    public async Task<IActionResult> Recompute([FromBody] RecomputeRequest request, CancellationToken cancellationToken)
    {
        if (request.To < request.From) return BadRequest(new ProblemDetails { Status = 400, Title = "Invalid date range", Detail = "To must be on or after From." });
        try
        {
            var count = await attendanceService.RecomputeAsync(request.From, request.To, request.EmployeeId, cancellationToken);
            return Ok(new { request.From, request.To, request.EmployeeId, summariesProcessed = count });
        }
        catch (ArgumentOutOfRangeException exception)
        {
            return BadRequest(new ProblemDetails { Status = 400, Title = "Invalid date range", Detail = exception.Message });
        }
    }
}
