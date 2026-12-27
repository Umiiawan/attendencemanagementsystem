using AttendanceSystem.Application.Services;
using AttendanceSystem.Application.Abstractions;
using AttendanceSystem.Application.Licensing;
using AttendanceSystem.Infrastructure.Persistence;
using AttendanceSystem.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace AttendanceSystem.Infrastructure.Licensing;

/// <summary>
/// Applies the owner-controlled activation credential to the local subscription. The credential is verified
/// against a BCrypt hash file; only the resulting dates and an audit event are persisted.
/// </summary>
public sealed class OwnerSubscriptionService(
    AppDbContext db,
    IConfiguration configuration,
    ILicenseService license,
    IAuditService audit,
    ILogger<OwnerSubscriptionService> logger) : IOwnerSubscriptionService
{
    /// <summary>Fixed commercial term: six calendar months per activation or renewal.</summary>
    public const int TermMonths = 6;

    public async Task<SubscriptionState> GetStateAsync(CancellationToken cancellationToken = default)
    {
        if ((await LicenseIntegritySeal.ForDatabaseAsync(configuration, db, cancellationToken)).Enabled &&
            (await license.GetStatusAsync(cancellationToken)).Status is "IntegrityInvalid" or "ClockRollback")
            return new SubscriptionState(false, null, null, null, 0);
        var row = await db.Subscriptions.AsNoTracking().SingleOrDefaultAsync(x => x.Id == 1, cancellationToken);
        return row is null
            ? new SubscriptionState(false, null, null, null, 0)
            : new SubscriptionState(true, row.ActivatedAt, row.ExpiresAt, row.LastRenewedAt, row.RenewalCount);
    }

    public async Task<SubscriptionApplyResult> ApplyAsync(OwnerCredentialRequest request, Guid? actorUserId,
        string? ipAddress, CancellationToken cancellationToken = default)
    {
        var requestId = request.RequestId is { } id && id != Guid.Empty ? id : Guid.NewGuid();
        var status = await license.GetStatusAsync(cancellationToken);
        if (string.Equals(status.Status, "ClockRollback", StringComparison.OrdinalIgnoreCase))
            return new SubscriptionApplyResult(SubscriptionApplyOutcome.ClockRollback, status.ExpiresAt, 0,
                "The system clock moved backwards. Correct the server time before activating or renewing.");

        if (status.Status == "IntegrityInvalid")
            return new SubscriptionApplyResult(SubscriptionApplyOutcome.NotConfigured, null, 0,
                "License integrity validation failed; contact the software owner.");

        var hashPath = OwnerCredentialFile.ResolvePath(configuration);
        if (!OwnerCredentialFile.IsConfigured(hashPath))
        {
            logger.LogError("Owner activation credential is not configured; activation and renewal are unavailable.");
            return new SubscriptionApplyResult(SubscriptionApplyOutcome.NotConfigured, null, 0,
                "Owner activation is not configured on this server. Ask the software owner to provision the activation credential.");
        }

        if (!OwnerCredentialFile.VerifyFile(hashPath, request.Credential))
        {
            await AuditFailureAsync("invalid-credential", requestId, actorUserId, cancellationToken);
            return new SubscriptionApplyResult(SubscriptionApplyOutcome.InvalidCredential, null, 0,
                "The activation credential is not valid.");
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        if (db.Database.IsRelational())
        {
            // Same lock as both bootstrap paths and account-security mutations; authorization cannot
            // race administrator creation or deactivation. Acquire it before the subscription lock.
            await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(526052, 3)", cancellationToken);
            await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(526052, 2)", cancellationToken);
        }
        var authorizationRequired = await db.Users.AnyAsync(x => x.Role == "admin", cancellationToken)
            || await db.InstallationStates.AnyAsync(x => x.Id == 1 && x.BootstrapCompletedAt != null, cancellationToken);
        if ((actorUserId is null && authorizationRequired) ||
            (actorUserId is not null && !await db.Users.AnyAsync(x => x.Id == actorUserId && x.Role == "admin" && x.IsActive, cancellationToken)))
            return new SubscriptionApplyResult(SubscriptionApplyOutcome.AdministratorRequired, null, 0,
                "Sign in as an administrator to renew the subscription.");

        var seal = await LicenseIntegritySeal.ForDatabaseAsync(configuration, db, cancellationToken);
        var hardwareId = seal.Enabled && license is ILicenseManagementService management
            ? await management.GetHardwareIdAsync(cancellationToken) : "";
        var verified = seal.Enabled ? seal.Verify(await LicenseIntegritySeal.CaptureAsync(db, cancellationToken), hardwareId, DateTimeOffset.UtcNow)
            : new LicenseIntegritySeal.Verification(true, false, null);
        if (!verified.Valid)
            return new SubscriptionApplyResult(SubscriptionApplyOutcome.NotConfigured, null, 0,
                "License integrity validation failed; contact the software owner.");

        var existingEvent = await db.SubscriptionEvents.AsNoTracking()
            .SingleOrDefaultAsync(x => x.RequestId == requestId, cancellationToken);
        if (existingEvent is not null)
        {
            await transaction.CommitAsync(cancellationToken);
            return new SubscriptionApplyResult(SubscriptionApplyOutcome.Duplicate, existingEvent.NewExpiresAt,
                DaysRemaining(existingEvent.NewExpiresAt), "This activation or renewal was already applied.");
        }

        var now = DateTimeOffset.UtcNow;
        var subscription = await db.Subscriptions.SingleOrDefaultAsync(x => x.Id == 1, cancellationToken);
        var activated = subscription is null;
        var previousExpiry = subscription?.ExpiresAt;
        // Expired: six months from the renewal date. Early renewal: six months from the existing expiry.
        var baseDate = previousExpiry is { } expiry && expiry > now ? expiry : now;
        var newExpiry = baseDate.AddMonths(TermMonths);

        if (subscription is null)
        {
            subscription = new AppSubscription { Id = 1, ActivatedAt = now, ExpiresAt = newExpiry, UpdatedAt = now };
            db.Subscriptions.Add(subscription);
        }
        else
        {
            subscription.ExpiresAt = newExpiry;
            subscription.LastRenewedAt = now;
            subscription.RenewalCount++;
            subscription.UpdatedAt = now;
        }

        var subscriptionEvent = new AppSubscriptionEvent
        {
            RequestId = requestId,
            Kind = activated ? "activation" : "renewal",
            CreatedAt = now,
            PreviousExpiresAt = previousExpiry ?? now,
            NewExpiresAt = newExpiry,
            ActorUserId = actorUserId,
            IpAddress = ipAddress
        };
        db.SubscriptionEvents.Add(subscriptionEvent);
        await db.SaveChangesAsync(cancellationToken);

        try
        {
            await audit.LogAsync(activated ? "license.subscription-activated" : "license.subscription-renewed",
                "Subscription", null,
                new { requestId, kind = subscriptionEvent.Kind, previousExpiresAt = previousExpiry, newExpiresAt = newExpiry, renewalCount = subscription.RenewalCount },
                cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogWarning(exception, "Unable to write subscription audit event {RequestId}", requestId);
        }

        if (seal.Enabled) seal.CommitAuthorizedMutation(verified, await LicenseIntegritySeal.CaptureAsync(db, cancellationToken), hardwareId, DateTimeOffset.UtcNow);
        await transaction.CommitAsync(cancellationToken);
        var days = DaysRemaining(newExpiry);
        return new SubscriptionApplyResult(activated ? SubscriptionApplyOutcome.Activated : SubscriptionApplyOutcome.Renewed,
            newExpiry, days, activated
                ? "Six-month subscription activated."
                : "Subscription renewed for six calendar months.");
    }

    private async Task AuditFailureAsync(string reason, Guid requestId, Guid? actorUserId, CancellationToken cancellationToken)
    {
        try
        {
            await audit.LogAsync("license.activation-failed", "Subscription", null,
                new { requestId, reason, actorUserId }, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogWarning(exception, "Unable to write activation-failure audit event");
        }
    }

    internal static int DaysRemaining(DateTimeOffset expiresAt)
        => (int)Math.Ceiling((expiresAt - DateTimeOffset.UtcNow).TotalDays);
}
