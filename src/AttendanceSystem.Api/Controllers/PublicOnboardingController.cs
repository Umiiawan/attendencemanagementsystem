using AttendanceSystem.Application.Abstractions;
using AttendanceSystem.Application.DTOs.Auth;
using AttendanceSystem.Application.Licensing;
using AttendanceSystem.Application.Services;
using AttendanceSystem.Infrastructure.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AttendanceSystem.Api.Controllers;

/// <summary>
/// Anonymous first-run surface: activation status, owner-controlled activation and one-time administrator
/// signup. The owner credential is accepted only in a request body, never returned or logged. Signup is
/// additionally restricted to the local server and closes permanently after the first administrator exists.
/// </summary>
[ApiController]
[AllowAnonymous]
[Route("api/v1/public/onboarding")]
public sealed class PublicOnboardingController(
    IOnboardingService onboarding,
    IOwnerSubscriptionService subscriptions,
    IAuthService auth,
    OwnerActivationLimiter limiter,
    ActivationRequestLimiter signupLimiter,
    IAuditService audit,
    ILogger<PublicOnboardingController> logger) : ControllerBase
{
    private string ClientIp => HttpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";

    [HttpGet]
    public async Task<IActionResult> Info(CancellationToken cancellationToken)
        => Ok(await onboarding.GetInfoAsync(cancellationToken));

    [HttpPost("activate")]
    [RequestSizeLimit(4_096)]
    public async Task<IActionResult> Activate([FromBody] OwnerCredentialRequest request, CancellationToken cancellationToken)
    {
        if (limiter.IsBlocked(ClientIp))
        {
            await AuditAsync("rate-limited", cancellationToken);
            return TooMany();
        }

        var result = await subscriptions.ApplyAsync(request, null, ClientIp, cancellationToken);
        switch (result.Outcome)
        {
            case SubscriptionApplyOutcome.InvalidCredential:
                limiter.RegisterFailure(ClientIp);
                return BadRequest(new ProblemDetails
                {
                    Status = 400, Title = "Activation failed", Detail = "The activation credential is not valid."
                });
            case SubscriptionApplyOutcome.NotConfigured:
                return StatusCode(503, new ProblemDetails
                {
                    Status = 503, Title = "Owner activation is not configured", Detail = result.Message
                });
            case SubscriptionApplyOutcome.ClockRollback:
                return Conflict(new ProblemDetails { Status = 409, Title = "System clock problem", Detail = result.Message });
            default:
                limiter.Reset(ClientIp);
                logger.LogInformation("Owner activation applied from {Ip} with outcome {Outcome}", ClientIp, result.Outcome);
                return Ok(await onboarding.GetInfoAsync(cancellationToken));
        }
    }

    [HttpPost("administrator")]
    [RequestSizeLimit(4_096)]
    public async Task<IActionResult> Administrator([FromBody] InitialAdministratorRequest request, CancellationToken cancellationToken)
    {
        if (signupLimiter.IsLimited(ClientIp))
        {
            await AuditAsync("signup-rate-limited", cancellationToken);
            return TooMany();
        }
        signupLimiter.Register(ClientIp);

        try
        {
            await onboarding.CreateInitialAdministratorAsync(request, ClientIp, cancellationToken);
        }
        catch (RemoteSignupForbiddenException exception)
        {
            return StatusCode(403, new ProblemDetails { Status = 403, Title = "Local signup required", Detail = exception.Message });
        }
        catch (SubscriptionInactiveException exception)
        {
            return Conflict(new ProblemDetails { Status = 409, Title = "Activation required", Detail = exception.Message });
        }
        catch (SignupClosedException exception)
        {
            return Conflict(new ProblemDetails { Status = 409, Title = "Signup closed", Detail = exception.Message });
        }
        catch (InitialAdministratorValidationException exception)
        {
            return BadRequest(new ProblemDetails { Status = 400, Title = "Invalid administrator details", Detail = exception.Message });
        }

        var login = await auth.LoginAsync(new LoginRequest
        {
            Username = request.Username.Trim().ToLowerInvariant(),
            Password = request.Password
        }, cancellationToken);
        if (!login.IsSuccess || login.Value is null)
        {
            logger.LogError("Initial administrator was created but automatic sign-in failed");
            return StatusCode(500, new ProblemDetails { Status = 500, Title = "Administrator created", Detail = "The administrator was created; sign in manually." });
        }
        return Ok(login.Value);
    }

    private async Task AuditAsync(string reason, CancellationToken cancellationToken)
    {
        try
        {
            await audit.LogAsync("license.activation-failed", "Subscription", null,
                new { reason, ip = ClientIp }, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogWarning(exception, "Unable to audit activation failure");
        }
    }

    private ObjectResult TooMany() => StatusCode(429, new ProblemDetails
    {
        Status = 429,
        Title = "Too many attempts",
        Detail = "Too many activation attempts. Wait 15 minutes and try again."
    });
}
