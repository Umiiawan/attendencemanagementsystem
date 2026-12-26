using AttendanceSystem.Application.Abstractions;
using AttendanceSystem.Application.Common;
using AttendanceSystem.Application.DTOs.MasterData;
using AttendanceSystem.Application.Services;
using AttendanceSystem.Application.Security;
using AttendanceSystem.Infrastructure.Persistence;
using AttendanceSystem.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace AttendanceSystem.Infrastructure.Services;

/// <summary>Admin-only user lifecycle management. Password hashes never leave this service.</summary>
public sealed class UserService(AppDbContext db, IPasswordHasher hasher, IAuditService audit, ILogger<UserService> logger) : IUserService
{
    public async Task<PagedResult<UserDto>> ListAsync(int page, int pageSize, string? search, CancellationToken cancellationToken)
    {
        var query = db.Users.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = $"%{search.Trim()}%";
            query = query.Where(x => EF.Functions.ILike(x.Username, pattern)
                || (x.FullName != null && EF.Functions.ILike(x.FullName, pattern)));
        }
        var total = await query.CountAsync(cancellationToken);
        var items = await query.OrderBy(x => x.Username).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(cancellationToken);
        return new PagedResult<UserDto>(items.Select(ToDto).ToList(), total, page, pageSize);
    }

    public async Task<UserDto?> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
        return user is null ? null : ToDto(user);
    }

    public async Task<Result<UserDto>> CreateAsync(CreateUserRequest request, CancellationToken cancellationToken)
    {
        var username = request.Username.Trim().ToLowerInvariant();
        if (username.Length < 3) return Result<UserDto>.Fail("Username must be at least 3 characters.", "INVALID_USERNAME");
        if (await db.Users.AnyAsync(x => x.Username.ToLower() == username, cancellationToken))
            return Result<UserDto>.Fail("Username is already in use.", "DUPLICATE_USERNAME");
        var role = UserRoles.Normalize(request.Role);
        if (!UserRoles.All.Contains(role))
            return Result<UserDto>.Fail("Role must be admin or user.", "INVALID_ROLE");
        if (PasswordPolicy.Validate(request.Password) is { } passwordError)
            return Result<UserDto>.Fail(passwordError, "WEAK_PASSWORD");

        var permissions = role == UserRoles.Admin ? [] : AppPermissions.Normalize(request.Permissions);
        if (role != UserRoles.Admin && AppPermissions.Unknown(request.Permissions) is { Length: > 0 } unknown)
            return Result<UserDto>.Fail($"Unsupported permission(s): {string.Join(", ", unknown)}.", "INVALID_PERMISSION");

        var user = new AppUser
        {
            Id = Guid.NewGuid(), Username = username, PasswordHash = hasher.Hash(request.Password),
            Role = role, PermissionsJson = AppPermissions.Serialize(permissions),
            FullName = request.FullName.Trim(), IsActive = true, CreatedAt = DateTime.UtcNow
        };
        db.Users.Add(user);
        await db.SaveChangesAsync(cancellationToken);
        await Audit("user.create", user.Id, new { user.Username, user.Role, user.FullName, permissions }, cancellationToken);
        return Result<UserDto>.Ok(ToDto(user));
    }

    public async Task<Result<UserDto>> UpdateAsync(Guid id, UpdateUserRequest request, CancellationToken cancellationToken)
    {
        await using var transaction = await UserMutationLock.AcquireAsync(db, cancellationToken);
        var user = await db.Users.SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (user is null) return Result<UserDto>.Fail("User was not found.", "NOT_FOUND");
        var role = UserRoles.Normalize(request.Role);
        if (!UserRoles.All.Contains(role))
            return Result<UserDto>.Fail("Role must be admin or user.", "INVALID_ROLE");

        var losesAdmin = user.Role == UserRoles.Admin && user.IsActive && (role != UserRoles.Admin || !request.IsActive);
        if (losesAdmin && !await AnotherActiveAdminExistsAsync(id, cancellationToken))
            return Result<UserDto>.Fail("At least one active administrator must remain.", "LAST_ADMIN");

        var beforeRole = user.Role;
        var beforeActive = user.IsActive;
        var beforePermissions = AppPermissions.ParseStored(user.PermissionsJson);
        string[] afterPermissions;
        if (role == UserRoles.Admin)
        {
            afterPermissions = [];
        }
        else if (request.Permissions is null)
        {
            afterPermissions = beforePermissions;
        }
        else
        {
            if (AppPermissions.Unknown(request.Permissions) is { Length: > 0 } unknown)
                return Result<UserDto>.Fail($"Unsupported permission(s): {string.Join(", ", unknown)}.", "INVALID_PERMISSION");
            afterPermissions = AppPermissions.Normalize(request.Permissions);
        }

        var before = new { user.FullName, user.Role, user.IsActive, Permissions = beforePermissions };
        user.FullName = request.FullName.Trim();
        user.Role = role;
        user.IsActive = request.IsActive;
        user.PermissionsJson = AppPermissions.Serialize(afterPermissions);
        var permissionsChanged = !beforePermissions.SequenceEqual(afterPermissions, StringComparer.Ordinal);
        if (!request.IsActive || beforeRole != role || permissionsChanged) user.TokenVersion++;
        await db.SaveChangesAsync(cancellationToken);
        if (transaction is not null) await transaction.CommitAsync(cancellationToken);
        await Audit("user.update", user.Id, new { Before = before, After = new { user.FullName, user.Role, user.IsActive, Permissions = afterPermissions } }, cancellationToken);
        if (beforeRole != role)
            await Audit("user.role-changed", user.Id, new { From = beforeRole, To = role }, cancellationToken);
        if (beforeActive != request.IsActive)
            await Audit(request.IsActive ? "user.account-activated" : "user.account-deactivated", user.Id, new { user.Username }, cancellationToken);
        if (permissionsChanged)
        {
            var added = afterPermissions.Except(beforePermissions, StringComparer.Ordinal).ToArray();
            var removed = beforePermissions.Except(afterPermissions, StringComparer.Ordinal).ToArray();
            await Audit("user.permissions-updated", user.Id, new { user.Username, Added = added, Removed = removed }, cancellationToken);
        }
        return Result<UserDto>.Ok(ToDto(user));
    }

    public async Task<Result> ResetPasswordAsync(Guid id, ResetPasswordRequest request, CancellationToken cancellationToken)
    {
        await using var transaction = await UserMutationLock.AcquireAsync(db, cancellationToken);
        var user = await db.Users.SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (user is null) return Result.Fail("User was not found.", "NOT_FOUND");
        if (PasswordPolicy.Validate(request.NewPassword) is { } passwordError)
            return Result.Fail(passwordError, "WEAK_PASSWORD");

        user.PasswordHash = hasher.Hash(request.NewPassword);
        user.TokenVersion++;
        await db.SaveChangesAsync(cancellationToken);
        if (transaction is not null) await transaction.CommitAsync(cancellationToken);
        await Audit("user.password-reset", user.Id, new { user.Username }, cancellationToken);
        return Result.Ok();
    }

    private Task<bool> AnotherActiveAdminExistsAsync(Guid excludedUserId, CancellationToken cancellationToken)
        => db.Users.AnyAsync(x => x.Id != excludedUserId && x.Role == UserRoles.Admin && x.IsActive, cancellationToken);

    private static UserDto ToDto(AppUser user)
        => new(user.Id, user.Username, user.FullName ?? string.Empty, user.Role, user.IsActive, user.LastLoginAt, user.CreatedAt,
            AppPermissions.ParseStored(user.PermissionsJson));

    private async Task Audit(string action, Guid id, object detail, CancellationToken cancellationToken)
    {
        try { await audit.LogAsync(action, "User", id, detail, cancellationToken); }
        catch (Exception exception) when (exception is not OperationCanceledException) { logger.LogWarning(exception, "Unable to write audit event {Action}", action); }
    }
}

public static class PasswordPolicy
{
    public const int MinimumLength = 12;

    /// <summary>Returns an error message, or null when the password satisfies the installation policy.</summary>
    public static string? Validate(string? password)
    {
        if (string.IsNullOrWhiteSpace(password) || password.Length < MinimumLength)
            return $"Password must be at least {MinimumLength} characters.";
        if (System.Text.Encoding.UTF8.GetByteCount(password) > 72) return "Password must be at most 72 UTF-8 bytes.";
        if (!password.Any(char.IsUpper) || !password.Any(char.IsLower))
            return "Password must contain upper case and lower case letters.";
        if (!password.Any(char.IsDigit)) return "Password must contain a number.";
        if (!password.Any(c => !char.IsLetterOrDigit(c))) return "Password must contain a symbol.";
        return null;
    }
}
