using System.Security.Claims;
using System.Text;
using AttendanceSystem.Api.Extensions;
using AttendanceSystem.Application.Security;
using AttendanceSystem.Infrastructure.Security;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.IdentityModel.Tokens;

namespace AttendanceSystem.Api.Extensions;

public static class AuthExtensions
{
    private static readonly PathString[] SignalRHubPaths =
    [
        new PathString("/ws/attendance"),
        new PathString("/ws/doors"),
        new PathString("/ws/devices")
    ];

    public static IServiceCollection AddJwtAuthentication(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var issuer = configuration["Jwt:Issuer"];
        var audience = configuration["Jwt:Audience"];
        var signingKey = configuration["Jwt:Key"];
        var expiryMinutes = configuration.GetValue<int?>("Jwt:ExpiryMinutes");

        if (string.IsNullOrWhiteSpace(issuer))
        {
            throw new InvalidOperationException("JWT issuer is not configured. Set Jwt:Issuer.");
        }

        if (string.IsNullOrWhiteSpace(audience))
        {
            throw new InvalidOperationException("JWT audience is not configured. Set Jwt:Audience.");
        }

        if (string.IsNullOrWhiteSpace(signingKey) || Encoding.UTF8.GetByteCount(signingKey) < 32)
        {
            throw new InvalidOperationException(
                "JWT signing key is missing or too short. Configure Jwt:Key with at least 32 UTF-8 bytes using user secrets or an environment variable.");
        }

        if (expiryMinutes is null or <= 0)
        {
            throw new InvalidOperationException("JWT expiry must be a positive Jwt:ExpiryMinutes value.");
        }

        var signingKeyBytes = Encoding.UTF8.GetBytes(signingKey);

        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(options =>
            {
                options.MapInboundClaims = false;
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidIssuer = issuer,
                    ValidAudience = audience,
                    IssuerSigningKey = new SymmetricSecurityKey(signingKeyBytes),
                    ValidateIssuer = true,
                    ValidateAudience = true,
                    ValidateLifetime = true,
                    RequireExpirationTime = true,
                    ValidateIssuerSigningKey = true,
                    ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
                    RoleClaimType = "role",
                    NameClaimType = "name",
                    ClockSkew = TimeSpan.FromMinutes(1)
                };

                options.Events = new JwtBearerEvents
                {
                    OnMessageReceived = context =>
                    {
                        var requestPath = context.HttpContext.Request.Path;
                        var isSignalRHub = SignalRHubPaths.Any(path =>
                            requestPath.StartsWithSegments(path));

                        if (isSignalRHub &&
                            context.Request.Query.TryGetValue("access_token", out var accessToken) &&
                            !string.IsNullOrEmpty(accessToken))
                        {
                            context.Token = accessToken;
                        }

                        return Task.CompletedTask;
                    },
                    OnTokenValidated = async context =>
                    {
                        var db = context.HttpContext.RequestServices.GetService(typeof(AttendanceSystem.Infrastructure.Persistence.AppDbContext))
                            as AttendanceSystem.Infrastructure.Persistence.AppDbContext;
                        if (db is null) { context.Fail("User store unavailable."); return; }

                        var subject = context.Principal?.FindFirst("sub")?.Value;
                        var versionText = context.Principal?.FindFirst("tv")?.Value;
                        if (!Guid.TryParse(subject, out var userId) || !int.TryParse(versionText, out var tokenVersion))
                        {
                            context.Fail("Token is missing identity claims.");
                            return;
                        }

                        var user = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.SingleOrDefaultAsync(
                            Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.AsNoTracking(db.Users)
                                .Where(candidate => candidate.Id == userId),
                            context.HttpContext.RequestAborted);
                        if (user is null || !user.IsActive || user.TokenVersion != tokenVersion)
                        {
                            context.Fail("Session is no longer valid. Sign in again.");
                            return;
                        }

                        // Authorization claims are never trusted blindly: they must still match the stored
                        // role and explicit permissions. Permission/role changes also bump TokenVersion.
                        var roleClaim = context.Principal?.FindFirst("role")?.Value;
                        var tokenPermissions = (context.Principal?.FindAll("perm") ?? Enumerable.Empty<Claim>()).Select(claim => claim.Value);
                        if (!SessionValidation.ClaimsMatchCurrentUser(user, roleClaim, tokenPermissions))
                            context.Fail("Session permissions changed. Sign in again.");
                    }
                };
            });

        services.AddAuthorization(options =>
        {
            options.FallbackPolicy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build();
            options.AddPolicy("AdminOnly", policy => policy.RequireRole(UserRoleNames.Admin));
            foreach (var permission in AppPermissions.All)
                options.AddPolicy(AppPermissions.PolicyName(permission), policy => policy.Requirements.Add(new PermissionRequirement(permission)));
            foreach (var (name, permissions) in PermissionPolicies.AnyOfPolicies)
                options.AddPolicy(name, policy => policy.Requirements.Add(new AnyPermissionRequirement(permissions)));
            foreach (var (name, permissions) in PermissionPolicies.AllOfPolicies)
                options.AddPolicy(name, policy =>
                {
                    foreach (var permission in permissions)
                        policy.Requirements.Add(new PermissionRequirement(permission));
                });
        });
        services.AddSingleton<IAuthorizationHandler, PermissionAuthorizationHandler>();
        services.AddSingleton<IAuthorizationHandler, AnyPermissionAuthorizationHandler>();

        return services;
    }
}
