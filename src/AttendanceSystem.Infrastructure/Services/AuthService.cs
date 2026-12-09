using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using AttendanceSystem.Application.Abstractions;
using AttendanceSystem.Application.Common;
using AttendanceSystem.Application.DTOs.Auth;
using AttendanceSystem.Application.Licensing;
using AttendanceSystem.Application.Services;
using AttendanceSystem.Infrastructure.Persistence;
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
    private readonly ILicenseService _license;
    private readonly ILogger<AuthService> _logger;

    public AuthService(
        AppDbContext dbContext,
        IPasswordHasher passwordHasher,
        IConfiguration configuration,
        IHttpContextAccessor httpContextAccessor,
        ILicenseService license,
        ILogger<AuthService> logger)
    {
        _dbContext = dbContext;
        _passwordHasher = passwordHasher;
        _configuration = configuration;
        _httpContextAccessor = httpContextAccessor;
        _license = license;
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

        var claims = new[]
        {
            new Claim("sub", user.Id.ToString()),
            new Claim("name", user.Username),
            new Claim("role", user.Role),
            new Claim("jti", Guid.NewGuid().ToString()),
            new Claim("tv", user.TokenVersion.ToString(System.Globalization.CultureInfo.InvariantCulture))
        };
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

        // Subscription state is verified on the backend as part of login; the client routes expired users to
        // the renewal screen without ever returning the owner credential.
        var status = await _license.GetStatusAsync(cancellationToken);
        var summary = new LoginLicenseSummary(status.Status, status.DaysRemaining, status.IsReadOnly,
            status.IsExpired, status.InGrace, status.RequiresActivation, status.ExpiresAt, status.WarningDays,
            status.GraceDays, status.Message);
        var response = new LoginResponse(
            new JwtSecurityTokenHandler().WriteToken(token),
            expiresAt,
            ToUserDto(user),
            summary);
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

        var user = await _dbContext.Users.SingleOrDefaultAsync(
            candidate => candidate.Id == userId && candidate.IsActive,
            cancellationToken);
        if (user is null || !_passwordHasher.Verify(request.OldPassword, user.PasswordHash))
        {
            return Result.Fail("Current password is incorrect.");
        }

        if (request.NewPassword.Length < 8)
        {
            return Result.Fail("New password must be at least 8 characters long.");
        }

        user.PasswordHash = _passwordHasher.Hash(request.NewPassword);
        user.TokenVersion++;
        await _dbContext.SaveChangesAsync(cancellationToken);
        return Result.Ok();
    }

    private static UserDto ToUserDto(AppUser user)
        => new(user.Id, user.Username, user.Role, user.FullName);
}
