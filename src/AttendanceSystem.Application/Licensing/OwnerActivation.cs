using System.ComponentModel.DataAnnotations;

namespace AttendanceSystem.Application.Licensing;

/// <summary>
/// Owner-controlled activation/renewal input. Deliberately a class with a redacted <see cref="ToString"/>:
/// records print every property, which would leak the master credential the first time anyone logs the request.
/// </summary>
public sealed class OwnerCredentialRequest
{
    [Required, StringLength(72, MinimumLength = 1)]
    public string Credential { get; init; } = string.Empty;

    /// <summary>Client-generated idempotency key. A retry of the same request never extends the term twice.</summary>
    public Guid? RequestId { get; init; }

    public override string ToString() => "OwnerCredentialRequest { Credential = \"[redacted]\", RequestId = " + RequestId + " }";
}

public enum SubscriptionApplyOutcome
{
    Activated,
    Renewed,
    Duplicate,
    InvalidCredential,
    NotConfigured,
    ClockRollback,
    AdministratorRequired
}

public sealed record SubscriptionApplyResult(
    SubscriptionApplyOutcome Outcome,
    DateTimeOffset? ExpiresAt,
    int DaysRemaining,
    string Message);

public sealed record SubscriptionState(
    bool HasSubscription,
    DateTimeOffset? ActivatedAt,
    DateTimeOffset? ExpiresAt,
    DateTimeOffset? LastRenewedAt,
    int RenewalCount);

public interface IOwnerSubscriptionService
{
    Task<SubscriptionState> GetStateAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Verifies the owner credential and creates the first six-month subscription or extends the current one.
    /// Expired subscriptions extend from the renewal date; early renewals extend from the existing expiry.
    /// </summary>
    Task<SubscriptionApplyResult> ApplyAsync(
        OwnerCredentialRequest request,
        Guid? actorUserId,
        string? ipAddress,
        CancellationToken cancellationToken = default);
}

/// <summary>First-run state for the activation → administrator signup → company setup flow.</summary>
public sealed record OnboardingInfoDto(
    string Status,
    int DaysRemaining,
    bool IsReadOnly,
    DateTimeOffset? ExpiresAt,
    DateTimeOffset? GraceEndsAt,
    bool RequiresActivation,
    bool InGrace,
    bool SubscriptionActive,
    bool AdminExists,
    bool SetupCompleted,
    bool OwnerCredentialConfigured,
    bool SignupAllowed,
    string HardwareId,
    string ProductName,
    string CompanyName,
    int WarningDays,
    int GraceDays,
    string Message,
    DTOs.Licensing.VendorContactDto Vendor);

/// <summary>Sanitized first-run/activation state. Subscription dates, counts and status details are absent.</summary>
public sealed record PublicOnboardingInfoDto(
    bool RequiresActivation,
    bool IsReadOnly,
    bool SubscriptionActive,
    bool AdminExists,
    bool SetupCompleted,
    bool OwnerCredentialConfigured,
    bool SignupAllowed,
    string HardwareId,
    string ProductName,
    string CompanyName,
    DTOs.Licensing.VendorContactDto Vendor);

public sealed class InitialAdministratorRequest
{
    [Required, StringLength(100, MinimumLength = 1)]
    public string FullName { get; init; } = string.Empty;

    [Required, StringLength(50, MinimumLength = 1)]
    public string Username { get; init; } = string.Empty;

    [Required, StringLength(256, MinimumLength = 12)]
    public string Password { get; init; } = string.Empty;

    public override string ToString() => $"InitialAdministratorRequest {{ Username = \"{Username}\", Password = \"[redacted]\" }}";
}

public interface IOnboardingService
{
    Task<OnboardingInfoDto> GetInfoAsync(CancellationToken cancellationToken = default);

    /// <summary>Creates the one-time initial administrator. Throws when signup is not allowed.</summary>
    Task<Guid> CreateInitialAdministratorAsync(InitialAdministratorRequest request, string? ipAddress,
        CancellationToken cancellationToken = default);
}

public sealed class OwnerCredentialNotConfiguredException(string message) : Exception(message);

public sealed class SignupClosedException(string message) : Exception(message);

public sealed class RemoteSignupForbiddenException(string message) : Exception(message);

public sealed class SubscriptionInactiveException(string message) : Exception(message);

public sealed class InitialAdministratorValidationException(string message) : Exception(message);
