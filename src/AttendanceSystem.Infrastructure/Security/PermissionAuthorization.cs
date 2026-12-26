using AttendanceSystem.Application.Security;
using Microsoft.AspNetCore.Authorization;

namespace AttendanceSystem.Infrastructure.Security;

public sealed record PermissionRequirement(string Permission) : IAuthorizationRequirement;

public sealed record AnyPermissionRequirement(params string[] Permissions) : IAuthorizationRequirement;

/// <summary>Admin is implicit-all. Users must hold the exact permission claim issued from the user record.</summary>
public sealed class PermissionAuthorizationHandler : AuthorizationHandler<PermissionRequirement>
{
    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, PermissionRequirement requirement)
    {
        if (context.User.Identity?.IsAuthenticated != true) return Task.CompletedTask;
        if (UserRoleNames.IsAdmin(context.User.FindFirst("role")?.Value)
            || context.User.HasClaim("perm", requirement.Permission))
            context.Succeed(requirement);
        return Task.CompletedTask;
    }
}

public sealed class AnyPermissionAuthorizationHandler : AuthorizationHandler<AnyPermissionRequirement>
{
    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, AnyPermissionRequirement requirement)
    {
        if (context.User.Identity?.IsAuthenticated != true) return Task.CompletedTask;
        if (UserRoleNames.IsAdmin(context.User.FindFirst("role")?.Value)
            || requirement.Permissions.Any(permission => context.User.HasClaim("perm", permission)))
            context.Succeed(requirement);
        return Task.CompletedTask;
    }
}
