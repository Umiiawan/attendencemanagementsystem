using AttendanceSystem.Application.Licensing;
using AttendanceSystem.Infrastructure.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AttendanceSystem.Api.Controllers;

[ApiController]
[Authorize(Policy = "AdminOnly")]
[Route("api/v1/diagnostics")]
public sealed class DiagnosticsController(DiagnosticsService diagnostics, BackupService backups, ILicenseEnforcement enforcement) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken cancellationToken) => Ok(await diagnostics.GetAsync(cancellationToken));

    /// <summary>Authorized manual backup. Runs pg_dump and records the verified result.</summary>
    [HttpPost("backup")]
    public async Task<IActionResult> Backup([FromBody] ManualBackupRequest? request, CancellationToken cancellationToken)
    {
        if (request is not { Confirm: true } || string.IsNullOrWhiteSpace(request.Reason))
            return BadRequest(new ProblemDetails { Status = 400, Title = "Confirmation required", Detail = "Manual backup requires confirm=true and a reason." });
        var policy = await enforcement.GetAsync(cancellationToken);
        if (!policy.AllowManagementWrites)
            return StatusCode(StatusCodes.Status402PaymentRequired, new ProblemDetails { Status = 402, Title = "License restricted", Detail = "Manual backup is a management action." });
        var outcome = await backups.RunAsync(cancellationToken);
        return outcome.Succeeded ? Ok(outcome) : StatusCode(StatusCodes.Status500InternalServerError, new ProblemDetails { Status = 500, Title = "Backup failed", Detail = outcome.Message });
    }

    public sealed record ManualBackupRequest(bool Confirm, string? Reason);
}
