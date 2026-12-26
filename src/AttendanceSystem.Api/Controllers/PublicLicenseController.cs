using System.Reflection;
using System.Text.Json;
using AttendanceSystem.Application.DTOs.Auth;
using AttendanceSystem.Application.DTOs.Licensing;
using AttendanceSystem.Application.Licensing;
using AttendanceSystem.Application.Services;
using AttendanceSystem.Infrastructure.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AttendanceSystem.Api.Controllers;

/// <summary>
/// Anonymous activation surface used before a valid license exists. Reading status/downloading a request is
/// rate-limited per IP; importing a license additionally requires valid administrator credentials and is never
/// available to unauthenticated callers.
/// </summary>
[ApiController]
[Authorize(Policy = "AdminOnly")]
[Route("api/v1/public/license")]
public sealed class PublicLicenseController(
    ILicenseService license,
    ILicenseManagementService management,
    IAuthService auth,
    LoginAttemptLimiter loginLimiter,
    ActivationRequestLimiter activationLimiter,
    IConfiguration config) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Status(CancellationToken cancellationToken)
        => Ok(await InfoAsync(cancellationToken));

    [HttpPost("request")]
    public async Task<IActionResult> RequestFile([FromBody] ActivationRequestInput input, CancellationToken cancellationToken)
    {
        var ip = HttpContext.Connection.RemoteIpAddress?.ToString();
        if (activationLimiter.IsLimited(ip))
            return StatusCode(429, new ProblemDetails { Status = 429, Title = "Too many requests", Detail = "Wait before downloading another license request." });
        activationLimiter.Register(ip);
        var status = await license.GetStatusAsync(cancellationToken);
        var request = new ActivationRequestFile(Guid.NewGuid(), await management.GetHardwareIdAsync(cancellationToken),
            status.ProductName ?? "Attendance System", input.CompanyName.Trim(), input.Email?.Trim(), DateTimeOffset.UtcNow,
            Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "1.0.0");
        var bytes = JsonSerializer.SerializeToUtf8Bytes(request, new JsonSerializerOptions { WriteIndented = true });
        return File(bytes, "application/json", $"license-request-{request.Hwid[..Math.Min(8, request.Hwid.Length)]}-{DateTime.UtcNow:yyyyMMdd}.json");
    }

    [HttpPost("import")]
    [RequestSizeLimit(1_048_576)]
    public async Task<IActionResult> Import([FromForm] string username, [FromForm] string password, [FromForm] IFormFile? file, CancellationToken cancellationToken)
    {
        var ip = HttpContext.Connection.RemoteIpAddress?.ToString();
        if (activationLimiter.IsLimited(ip))
            return StatusCode(429, new ProblemDetails { Status = 429, Title = "Too many attempts", Detail = "Wait before trying activation again." });
        if (loginLimiter.IsBlocked(username ?? string.Empty, ip))
            return StatusCode(429, new ProblemDetails { Status = 429, Title = "Too many attempts", Detail = "Too many failed sign-in attempts. Wait 15 minutes and try again." });
        activationLimiter.Register(ip);
        var result = await auth.LoginAsync(new LoginRequest { Username = username ?? string.Empty, Password = password ?? string.Empty }, cancellationToken);
        if (!result.IsSuccess || result.Value is null)
        {
            loginLimiter.RegisterFailure(username ?? string.Empty, ip);
            return Unauthorized(new ProblemDetails { Status = 401, Title = "Administrator authentication failed", Detail = result.Error });
        }
        if (!string.Equals(result.Value.User.Role, "admin", StringComparison.OrdinalIgnoreCase))
            return StatusCode(403, new ProblemDetails { Status = 403, Title = "Administrator role required", Detail = "Only an administrator can import a license." });
        loginLimiter.Reset(username ?? string.Empty, ip);
        if (file is null || file.Length == 0)
            return BadRequest(new ProblemDetails { Status = 400, Title = "License file is required." });
        try
        {
            await using var stream = file.OpenReadStream();
            await management.ImportAsync(stream, cancellationToken);
            return Ok(await InfoAsync(cancellationToken));
        }
        catch (LicenseConfigurationException ex) { return StatusCode(503, new ProblemDetails { Status = 503, Title = "License verification is not configured", Detail = ex.Message }); }
        catch (InvalidDataException ex) { return BadRequest(new ProblemDetails { Status = 400, Title = "Invalid license file", Detail = ex.Message }); }
        catch (System.Security.Cryptography.CryptographicException) { return BadRequest(new ProblemDetails { Status = 400, Title = "License signature validation failed" }); }
    }

    private async Task<ActivationInfoDto> InfoAsync(CancellationToken cancellationToken)
    {
        var status = await license.GetStatusAsync(cancellationToken);
        var hwid = await management.GetHardwareIdAsync(cancellationToken);
        var vendor = new VendorContactDto(
            string.IsNullOrWhiteSpace(config["Vendor:ProviderName"]) ? "Attendance System" : config["Vendor:ProviderName"]!.Trim(),
            NullIfBlank(config["Vendor:SupportEmail"]), NullIfBlank(config["Vendor:SupportPhone"]),
            NullIfBlank(config["Vendor:WhatsApp"]), NullIfBlank(config["Vendor:Website"]),
            string.IsNullOrWhiteSpace(config["Vendor:RenewalInstructions"])
                ? "Send the downloaded license request file to your software supplier, then import the signed .lic file."
                : config["Vendor:RenewalInstructions"]!.Trim());
        return new ActivationInfoDto(status.Status, status.DaysRemaining, status.IsReadOnly, status.Message, hwid,
            status.ProductName ?? "Attendance System", status.IssuedAt, status.ValidityStart, status.ExpiresAt,
            status.CustomerName, status.GraceDays, status.WarningDays, status.RequiresActivation, vendor);
    }

    private static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
