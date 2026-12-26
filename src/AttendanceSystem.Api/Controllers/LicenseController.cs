using System.Security.Claims;
using AttendanceSystem.Application.Abstractions;
using AttendanceSystem.Application.DTOs.Licensing;
using AttendanceSystem.Application.Licensing;
using AttendanceSystem.Application.Services;
using AttendanceSystem.Infrastructure.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AttendanceSystem.Api.Controllers;

[ApiController, Authorize, Route("api/v1/license")]
public sealed class LicenseController(
    ILicenseService license,
    ILicenseManagementService management,
    IOwnerSubscriptionService subscriptions,
    ILicenseEnforcement enforcement,
    OwnerActivationLimiter activationLimiter,
    IAuditService audit,
    ILogger<LicenseController> logger) : ControllerBase
{
    /// <summary>Minimal non-sensitive access state for all authenticated accounts.</summary>
    [HttpGet("access-state")]
    public async Task<IActionResult> AccessState(CancellationToken ct)
    {
        var state = await enforcement.GetAsync(ct);
        return Ok(new LicenseAccessStateDto(!state.AllowManagementWrites, state.AllowReporting,
            "This operation is currently unavailable. Please contact your system administrator."));
    }

    [HttpGet("status"), Authorize(Policy = "AdminOnly")]
    public async Task<IActionResult> Status(CancellationToken ct) => Ok(await license.GetStatusAsync(ct));

    [HttpGet("hwid"), Authorize(Policy = "AdminOnly")]
    public async Task<IActionResult> HardwareId(CancellationToken ct) => Ok(new { hardwareId = await management.GetHardwareIdAsync(ct) });

    [HttpPost("import"), Authorize(Policy = "AdminOnly"), Consumes("multipart/form-data")]
    [RequestSizeLimit(1_048_576)]
    public async Task<IActionResult> Import([FromForm] IFormFile? file, CancellationToken ct)
    {
        if (file is null || file.Length == 0) return BadRequest(new ProblemDetails { Status = 400, Title = "License file is required." });
        if (file.Length > 1_048_576) return StatusCode(413, new ProblemDetails { Status = 413, Title = "License file is too large." });
        try { await using var stream = file.OpenReadStream(); return Ok(await management.ImportAsync(stream, ct)); }
        catch (LicenseConfigurationException ex) { return StatusCode(503, new ProblemDetails { Status = 503, Title = "License verification is not configured", Detail = ex.Message }); }
        catch (InvalidDataException ex) { return BadRequest(new ProblemDetails { Status = 400, Title = "Invalid license file", Detail = ex.Message }); }
        catch (System.Security.Cryptography.CryptographicException) { return BadRequest(new ProblemDetails { Status = 400, Title = "License signature validation failed" }); }
    }

    /// <summary>
    /// Owner-controlled renewal for administrators only. The backend verifies the credential, extends the term
    /// atomically and returns fresh license status. Normal users receive no activation or renewal surface.
    /// </summary>
    [HttpPost("renew"), Authorize(Policy = "AdminOnly")]
    [RequestSizeLimit(4_096)]
    public async Task<IActionResult> Renew([FromBody] OwnerCredentialRequest request, CancellationToken ct)
    {
        var userId = Guid.TryParse(User.FindFirstValue("sub"), out var parsed) ? parsed : (Guid?)null;
        if (userId is null) return Unauthorized();
        var ip = HttpContext.Connection.RemoteIpAddress?.ToString();
        var key = $"renew|{userId?.ToString() ?? ip ?? "unknown"}";
        var ipKey = $"renew-ip|{ip ?? "unknown"}";
        if (activationLimiter.IsBlocked(key) || activationLimiter.IsBlocked(ipKey))
        {
            await AuditFailureAsync("rate-limited", ct);
            return StatusCode(429, new ProblemDetails { Status = 429, Title = "Too many attempts", Detail = "Too many renewal attempts. Wait 15 minutes and try again." });
        }

        var result = await subscriptions.ApplyAsync(request, userId, ip, ct);
        switch (result.Outcome)
        {
            case SubscriptionApplyOutcome.AdministratorRequired:
                return Forbid();
            case SubscriptionApplyOutcome.InvalidCredential:
                activationLimiter.RegisterFailure(key);
                activationLimiter.RegisterFailure(ipKey);
                await AuditFailureAsync("invalid-credential", ct);
                return BadRequest(new ProblemDetails { Status = 400, Title = "Renewal failed", Detail = "The activation credential is not valid." });
            case SubscriptionApplyOutcome.NotConfigured:
                return StatusCode(503, new ProblemDetails { Status = 503, Title = "Owner activation is not configured", Detail = result.Message });
            case SubscriptionApplyOutcome.ClockRollback:
                return Conflict(new ProblemDetails { Status = 409, Title = "System clock problem", Detail = result.Message });
            default:
                activationLimiter.Reset(key);
                activationLimiter.Reset(ipKey);
                logger.LogInformation("Owner renewal applied for user {UserId} with outcome {Outcome}", userId, result.Outcome);
                return Ok(await license.GetStatusAsync(ct));
        }
    }

    private async Task AuditFailureAsync(string reason, CancellationToken ct)
    {
        var userId = Guid.TryParse(User.FindFirstValue("sub"), out var parsed) ? parsed : (Guid?)null;
        try
        {
            await audit.LogAsync("license.activation-failed", "Subscription", null,
                new { reason, userId, source = "renewal" }, ct);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogWarning(exception, "Unable to audit renewal failure");
        }
    }

    [HttpGet("renewal-request/{id:guid}/download"), Authorize(Policy = "AdminOnly")]
    public async Task<IActionResult> DownloadRenewalRequest(Guid id, CancellationToken ct)
    {
        try
        {
            var file = await management.GetRenewalRequestAsync(id, ct);
            var json = System.Text.Json.JsonSerializer.Serialize(file, new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
            return File(System.Text.Encoding.UTF8.GetBytes(json), "application/json", $"renewal-request-{file.Hwid[..Math.Min(8, file.Hwid.Length)]}-{file.RequestedAt:yyyyMMdd}.json");
        }
        catch (KeyNotFoundException) { return NotFound(); }
    }

    [HttpPost("renewal-request"), Authorize(Policy = "AdminOnly")]
    public async Task<IActionResult> Renewal([FromBody] RenewalRequestDto request, CancellationToken ct)
        => StatusCode(201, await management.RequestRenewalAsync(request.CustomerName, request.Notes, ct));

    [HttpGet("history"), Authorize(Policy = "AdminOnly")]
    public async Task<IActionResult> History(CancellationToken ct) => Ok(await management.GetHistoryAsync(ct));
}
