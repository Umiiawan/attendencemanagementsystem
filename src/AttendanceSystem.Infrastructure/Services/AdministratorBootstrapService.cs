using System.Security.Cryptography;
using System.Text;
using AttendanceSystem.Application.Abstractions;
using AttendanceSystem.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AttendanceSystem.Infrastructure.Services;

public sealed class AdministratorBootstrapService(AppDbContext db, IPasswordHasher passwordHasher)
{
    public static IReadOnlySet<string> SupportedRoles { get; } = new HashSet<string>(StringComparer.Ordinal)
        { "admin", "hr", "guard" };

    public async Task BootstrapAsync(string configuredSecret, string providedSecret, string fullName,
        string username, string password, CancellationToken cancellationToken = default)
    {
        if (!await db.Database.CanConnectAsync(cancellationToken))
            throw new InvalidOperationException("PostgreSQL is unavailable.");
        if ((await db.Database.GetPendingMigrationsAsync(cancellationToken)).Any())
            throw new InvalidOperationException("Apply all database migrations before bootstrapping the administrator.");
        if (Encoding.UTF8.GetByteCount(configuredSecret) < 32)
            throw new ArgumentException("The configured bootstrap secret must contain at least 32 UTF-8 bytes.", nameof(configuredSecret));
        var expected = SHA256.HashData(Encoding.UTF8.GetBytes(configuredSecret));
        var supplied = SHA256.HashData(Encoding.UTF8.GetBytes(providedSecret));
        if (!CryptographicOperations.FixedTimeEquals(expected, supplied))
            throw new UnauthorizedAccessException("Invalid bootstrap secret.");
        ValidateInput(fullName, username, password);

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(526052, 1)", cancellationToken);
        if (await db.Users.AnyAsync(x => x.Role == "admin" && x.IsActive, cancellationToken))
            throw new InvalidOperationException("An active administrator already exists; bootstrap is one-time only.");
        var normalizedUsername = username.Trim().ToLowerInvariant();
        if (await db.Users.AnyAsync(x => x.Username.ToLower() == normalizedUsername, cancellationToken))
            throw new InvalidOperationException("That username is already in use.");
        var state = await db.InstallationStates.SingleOrDefaultAsync(x => x.Id == 1, cancellationToken);
        if (state?.BootstrapCompletedAt is not null)
            throw new InvalidOperationException("Bootstrap has already been completed.");

        db.Users.Add(new AppUser
        {
            Id = Guid.NewGuid(), Username = normalizedUsername, PasswordHash = passwordHasher.Hash(password),
            Role = "admin", FullName = fullName.Trim(), IsActive = true, CreatedAt = DateTime.UtcNow
        });
        if (state is null) db.InstallationStates.Add(new AppInstallationState { Id = 1, BootstrapCompletedAt = DateTimeOffset.UtcNow });
        else state.BootstrapCompletedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private static void ValidateInput(string fullName, string username, string password)
    {
        if (string.IsNullOrWhiteSpace(fullName) || fullName.Trim().Length > 100)
            throw new ArgumentException("Administrator full name is required and must be at most 100 characters.", nameof(fullName));
        if (string.IsNullOrWhiteSpace(username) || username.Trim().Length > 50)
            throw new ArgumentException("Administrator username is required and must be at most 50 characters.", nameof(username));
        if (password.Length < 12 || !password.Any(char.IsUpper) || !password.Any(char.IsLower) ||
            !password.Any(char.IsDigit) || !password.Any(c => !char.IsLetterOrDigit(c)))
            throw new ArgumentException("Password must be at least 12 characters and contain upper case, lower case, a number, and a symbol.", nameof(password));
    }
}

public sealed record InstallationStatus(bool DatabaseInitialized, int PendingMigrations, bool AdministratorCreated, bool BootstrapCompleted);

public sealed class InstallationStatusService(AppDbContext db)
{
    public async Task<InstallationStatus> GetAsync(CancellationToken cancellationToken = default)
    {
        if (!await db.Database.CanConnectAsync(cancellationToken))
            return new(false, -1, false, false);
        var pending = (await db.Database.GetPendingMigrationsAsync(cancellationToken)).Count();
        if (pending > 0) return new(true, pending, false, false);
        var administrator = await db.Users.AsNoTracking().AnyAsync(x => x.Role == "admin" && x.IsActive, cancellationToken);
        var completed = await db.InstallationStates.AsNoTracking().AnyAsync(x => x.Id == 1 && x.BootstrapCompletedAt != null, cancellationToken);
        return new(true, 0, administrator, administrator || completed);
    }
}
