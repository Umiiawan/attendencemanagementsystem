using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using AttendanceSystem.Application.Abstractions;
using AttendanceSystem.Application.Common;
using AttendanceSystem.Application.DTOs.Auth;
using AttendanceSystem.Application.Security;
using AttendanceSystem.Application.Services;
using AttendanceSystem.Infrastructure.Persistence;
using AttendanceSystem.Infrastructure.Security;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

namespace AttendanceSystem.Infrastructure.Services;

public sealed class AuthService : IAuthService
{
    private readonly AppDbContext _dbContext;
    private readonly IPasswordHasher _passwordHasher;
    private readonly IConfiguration _configuration;
    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly ILogger<AuthService> _logger;

    public AuthService(
        AppDbContext dbContext,
        IPasswordHasher passwordHasher,
        IConfiguration configuration,
        IHttpContextAccessor httpContextAccessor,
        ILogger<AuthService> logger)
    {
        _dbContext = dbContext;
        _passwordHasher = passwordHasher;
        _configuration = configuration;
        _httpContextAccessor = httpContextAccessor;
        _logger = logger;
    }

    public async Task<Result<LoginResponse>> LoginAsync(
        LoginRequest request,
        CancellationToken cancellationToken)
    {
        var normalizedUsername = request.Username.Trim().ToLowerInvariant();
        var user = await _dbContext.Users.SingleOrDefaultAsync(
            candidate => candidate.Username.ToLower() == normalizedUsername,
            cancellationToken);

        if (user is null || !user.IsActive || !_passwordHasher.Verify(request.Password, user.PasswordHash))
        {
            _logger.LogWarning("Authentication failed for username {Username}", normalizedUsername);
            return Result<LoginResponse>.Fail("Invalid username or password.");
        }

        var issuer = _configuration["Jwt:Issuer"]!;
        var audience = _configuration["Jwt:Audience"]!;
        var key = _configuration["Jwt:Key"]!;
        var expiryMinutes = _configuration.GetValue<int>("Jwt:ExpiryMinutes");
        var expiresAt = DateTime.UtcNow.AddMinutes(expiryMinutes);

        var permissions = user.Role == UserRoleNames.Admin ? [] : AppPermissions.ParseStored(user.PermissionsJson);
        var claims = new List<Claim>
        {
            new("sub", user.Id.ToString()),
            new("name", user.Username),
            new("role", user.Role),
            new("jti", Guid.NewGuid().ToString()),
            new("tv", user.TokenVersion.ToString(System.Globalization.CultureInfo.InvariantCulture))
        };
        claims.AddRange(permissions.Select(permission => new Claim("perm", permission)));
        var credentials = new SigningCredentials(
            new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key)),
            SecurityAlgorithms.HmacSha256);
        var token = new JwtSecurityToken(
            issuer,
            audience,
            claims,
            expires: expiresAt,
            signingCredentials: credentials);

        user.LastLoginAt = DateTime.UtcNow;
        await _dbContext.SaveChangesAsync(cancellationToken);

        // Licensing state is deliberately not part of the login response; authorized administrators read it
        // from the admin-only license endpoints after authentication.
        var response = new LoginResponse(
            new JwtSecurityTokenHandler().WriteToken(token),
            expiresAt,
            ToUserDto(user));
        return Result<LoginResponse>.Ok(response);
    }

    public async Task<Result<UserDto>> GetCurrentUserAsync(CancellationToken cancellationToken)
    {
        var subject = _httpContextAccessor.HttpContext?.User.FindFirstValue("sub");
        if (!Guid.TryParse(subject, out var userId))
        {
            return Result<UserDto>.Fail("Authenticated user identity is missing.");
        }

        var user = await _dbContext.Users.AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.Id == userId && candidate.IsActive, cancellationToken);
        return user is null
            ? Result<UserDto>.Fail("User account is unavailable.")
            : Result<UserDto>.Ok(ToUserDto(user));
    }

    public async Task<Result> ChangePasswordAsync(
        ChangePasswordRequest request,
        CancellationToken cancellationToken)
    {
        var subject = _httpContextAccessor.HttpContext?.User.FindFirstValue("sub");
        if (!Guid.TryParse(subject, out var userId))
        {
            return Result.Fail("Authenticated user identity is missing.");
        }

        await using var transaction = await UserMutationLock.AcquireAsync(_dbContext, cancellationToken);
        var user = await _dbContext.Users.SingleOrDefaultAsync(
            candidate => candidate.Id == userId && candidate.IsActive,
            cancellationToken);
        if (user is null || !_passwordHasher.Verify(request.OldPassword, user.PasswordHash))
        {
            return Result.Fail("Current password is incorrect.");
        }

        if (PasswordPolicy.Validate(request.NewPassword) is { } passwordError)
            return Result.Fail(passwordError);

        user.PasswordHash = _passwordHasher.Hash(request.NewPassword);
        user.TokenVersion++;
        await _dbContext.SaveChangesAsync(cancellationToken);
        if (transaction is not null) await transaction.CommitAsync(cancellationToken);
        return Result.Ok();
    }

    // Account-wide revocation intentionally reuses existing durable TokenVersion (no session schema migration).
    public async Task<Result> LogoutAsync(CancellationToken cancellationToken)
    {
        var principal = _httpContextAccessor.HttpContext?.User;
        if (!Guid.TryParse(principal?.FindFirstValue("sub"), out var id) ||
            !int.TryParse(principal?.FindFirstValue("tv"), out var version))
            return Result.Fail("Authenticated session identity is missing.");
        await using var transaction = await UserMutationLock.AcquireAsync(_dbContext, cancellationToken);
        var user = await _dbContext.Users.SingleOrDefaultAsync(x => x.Id == id && x.IsActive, cancellationToken);
        if (user is null || user.TokenVersion != version) return Result.Fail("Session is no longer valid.");
        user.TokenVersion++;
        await _dbContext.SaveChangesAsync(cancellationToken);
        if (transaction is not null) await transaction.CommitAsync(cancellationToken);
        return Result.Ok();
    }

    private static UserDto ToUserDto(AppUser user)
        => new(user.Id, user.Username, user.Role, user.FullName,
            user.Role == UserRoleNames.Admin ? [] : AppPermissions.ParseStored(user.PermissionsJson));
}
