using System.Net;
using AttendanceSystem.Application.Abstractions;
using AttendanceSystem.Application.Licensing;
using AttendanceSystem.Application.Services;
using AttendanceSystem.Application.Settings;
using AttendanceSystem.Infrastructure.Persistence;
using AttendanceSystem.Infrastructure.Security;
using AttendanceSystem.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace AttendanceSystem.Infrastructure.Licensing;

/// <summary>
/// First-run onboarding: activation before the administrator account, one-time local administrator signup,
/// then company setup. Public signup is closed permanently once the first administrator exists.
/// </summary>
public sealed class OnboardingService(
    AppDbContext db,
    ILicenseService license,
    ILicenseManagementService management,
    IOwnerSubscriptionService subscriptions,
    IPasswordHasher passwordHasher,
    IAuditService audit,
    IConfiguration configuration,
    ILogger<OnboardingService> logger) : IOnboardingService
{
    public async Task<OnboardingInfoDto> GetInfoAsync(CancellationToken cancellationToken = default)
    {
        var status = await license.GetStatusAsync(cancellationToken);
        var subscription = await subscriptions.GetStateAsync(cancellationToken);
        var hwid = await management.GetHardwareIdAsync(cancellationToken);
        var adminExists = await db.Users.AsNoTracking().AnyAsync(x => x.Role == "admin", cancellationToken);
        var bootstrapCompleted = await db.InstallationStates.AsNoTracking()
            .AnyAsync(x => x.Id == 1 && x.BootstrapCompletedAt != null, cancellationToken);
        var setupCompleted = await db.Settings.AsNoTracking()
            .AnyAsync(x => x.Key == SetupStateService.CompletedKey, cancellationToken);
        var companyName = await db.Settings.AsNoTracking().Where(x => x.Key == SystemSettingsKeys.CompanyName)
            .Select(x => x.Value).FirstOrDefaultAsync(cancellationToken);
        var active = status.IsActive || status.InGrace;

        return new OnboardingInfoDto(
            Status: status.Status,
            DaysRemaining: status.DaysRemaining,
            IsReadOnly: status.IsReadOnly,
            ExpiresAt: subscription.ExpiresAt ?? status.ExpiresAt,
            GraceEndsAt: status.GraceEndsAt,
            RequiresActivation: status.RequiresActivation,
            InGrace: status.InGrace,
            SubscriptionActive: active,
            AdminExists: adminExists,
            SetupCompleted: setupCompleted,
            OwnerCredentialConfigured: OwnerCredentialFile.IsConfigured(OwnerCredentialFile.ResolvePath(configuration)),
            SignupAllowed: !adminExists && !bootstrapCompleted && active,
            HardwareId: hwid,
            ProductName: status.ProductName ?? "Attendance System",
            CompanyName: string.IsNullOrWhiteSpace(companyName) ? "Attendance System" : companyName!,
            WarningDays: status.WarningDays,
            GraceDays: status.GraceDays,
            Message: status.Message ?? string.Empty,
            Vendor: VendorContactResolver.Resolve(configuration));
    }

    public async Task<Guid> CreateInitialAdministratorAsync(InitialAdministratorRequest request, string? ipAddress,
        CancellationToken cancellationToken = default)
    {
        if (!configuration.GetValue("License:AllowRemoteSignup", false) && !IsLocal(ipAddress))
            throw new RemoteSignupForbiddenException("The initial administrator can only be created from the server that hosts the application.");

        Validate(request);

        var status = await license.GetStatusAsync(cancellationToken);
        if (!status.IsActive && !status.InGrace)
            throw new SubscriptionInactiveException("Activate the six-month subscription before creating the administrator account.");

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        if (db.Database.IsRelational())
            await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(526052, 3)", cancellationToken);

        // Any administrator row, active or not, is permanent evidence that initial signup already happened.
        if (await db.Users.AnyAsync(x => x.Role == "admin", cancellationToken))
            throw new SignupClosedException("An administrator account already exists. Public signup is permanently disabled.");
        var state = await db.InstallationStates.SingleOrDefaultAsync(x => x.Id == 1, cancellationToken);
        if (state?.BootstrapCompletedAt is not null)
            throw new SignupClosedException("Initial administrator signup has already been completed.");

        var normalizedUsername = request.Username.Trim().ToLowerInvariant();
        if (await db.Users.AnyAsync(x => x.Username.ToLower() == normalizedUsername, cancellationToken))
            throw new SignupClosedException("That username is already in use.");

        var user = new AppUser
        {
            Id = Guid.NewGuid(),
            Username = normalizedUsername,
            PasswordHash = passwordHasher.Hash(request.Password),
            Role = "admin",
            FullName = request.FullName.Trim(),
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        };
        db.Users.Add(user);
        if (state is null) db.InstallationStates.Add(new AppInstallationState { Id = 1, BootstrapCompletedAt = DateTimeOffset.UtcNow });
        else state.BootstrapCompletedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(cancellationToken);

        try
        {
            await audit.LogAsync("auth.initial-administrator", "User", user.Id,
                new { user.Username, user.FullName, ipAddress }, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogWarning(exception, "Unable to audit initial administrator creation");
        }

        await transaction.CommitAsync(cancellationToken);
        return user.Id;
    }

    private static bool IsLocal(string? ipAddress)
        => string.IsNullOrWhiteSpace(ipAddress)
            || IPAddress.TryParse(ipAddress, out var address) && IPAddress.IsLoopback(address);

    private static void Validate(InitialAdministratorRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.FullName) || request.FullName.Trim().Length > 100)
            throw new InitialAdministratorValidationException("Administrator full name is required and must be at most 100 characters.");
        if (string.IsNullOrWhiteSpace(request.Username) || request.Username.Trim().Length > 50
            || !System.Text.RegularExpressions.Regex.IsMatch(request.Username.Trim(), "^[A-Za-z0-9._-]+$"))
            throw new InitialAdministratorValidationException("Username must be 1-50 characters and use letters, digits, dots, underscores or hyphens.");
        if (request.Password.Length < 12 || !request.Password.Any(char.IsUpper) || !request.Password.Any(char.IsLower)
            || !request.Password.Any(char.IsDigit) || !request.Password.Any(c => !char.IsLetterOrDigit(c)))
            throw new InitialAdministratorValidationException("Password must be at least 12 characters and contain upper case, lower case, a number, and a symbol.");
    }
}
