using System.ComponentModel.DataAnnotations;

using AttendanceSystem.Application.Services;
using AttendanceSystem.Application.Security;
using AttendanceSystem.Application.DTOs.Reports;
using AttendanceSystem.Api.Reporting;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace AttendanceSystem.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/v1/reports")]
public sealed class ReportsController(IReportService reports) : ControllerBase
{
    private static readonly HashSet<string> ReportTypes = new(StringComparer.OrdinalIgnoreCase)
        { "daily", "monthly", "late", "absent", "overtime", "access-log", "denied-access", "movement" };

    [HttpGet("{type}/preview"), Authorize(Policy = PermissionPolicies.ReportsView)]
    [ProducesResponseType<ReportPreviewDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Preview(string type, [FromQuery, BindRequired] DateOnly from, [FromQuery, BindRequired] DateOnly to,
        [FromQuery] Guid? dept = null, [FromQuery] Guid? employeeId = null,
        [FromQuery, Range(1, int.MaxValue)] int page = 1, [FromQuery, Range(1, 100)] int pageSize = 25,
        CancellationToken cancellationToken = default)
    {
        if (!ReportTypes.Contains(type)) return BadRequest(new ProblemDetails { Status = 400, Title = "Unsupported report type" });
        if (to < from) return BadRequest(new ProblemDetails { Status = 400, Title = "Invalid date range", Detail = "To must be on or after From." });
        if (to.DayNumber - from.DayNumber > 366) return BadRequest(new ProblemDetails { Status = 400, Title = "Invalid date range", Detail = "A report range cannot exceed 367 calendar days." });
        return Ok(await reports.PreviewAsync(type, from, to, dept, employeeId, page, pageSize, cancellationToken));
    }

    [HttpGet("{type}"), Authorize(Policy = PermissionPolicies.ReportsExportWithView)]
    public async Task<IActionResult> Export(string type, [FromQuery, BindRequired] DateOnly from, [FromQuery, BindRequired] DateOnly to,
        [FromQuery] Guid? dept = null, [FromQuery] Guid? employeeId = null, [FromQuery] string format = "xlsx",
        CancellationToken cancellationToken = default)
    {
        if (!ReportTypes.Contains(type)) return BadRequest(new ProblemDetails { Status = 400, Title = "Unsupported report type" });
        if (to < from) return BadRequest(new ProblemDetails { Status = 400, Title = "Invalid date range", Detail = "To must be on or after From." });
        if (to.DayNumber - from.DayNumber > 366) return BadRequest(new ProblemDetails { Status = 400, Title = "Invalid date range", Detail = "A report range cannot exceed 367 calendar days." });
        if (!format.Equals("xlsx", StringComparison.OrdinalIgnoreCase) && !format.Equals("pdf", StringComparison.OrdinalIgnoreCase))
            return BadRequest(new ProblemDetails { Status = 400, Title = "Unsupported report format", Detail = "Format must be XLSX or PDF." });
        var report = await reports.GenerateAsync(type, from, to, dept, employeeId, cancellationToken);
        var suffix = $"{from:yyyyMMdd}-{to:yyyyMMdd}";
        var fileName = $"{report.Type}-{suffix}.{format.ToLowerInvariant()}";
        if (format.Equals("xlsx", StringComparison.OrdinalIgnoreCase))
            return File(ReportFileWriter.Xlsx(report, from, to), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", fileName);
        return File(ReportFileWriter.Pdf(report, from, to), "application/pdf", fileName);
    }
}
