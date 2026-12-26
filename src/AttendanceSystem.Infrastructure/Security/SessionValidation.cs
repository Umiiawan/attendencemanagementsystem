using AttendanceSystem.Application.Security;
using AttendanceSystem.Infrastructure.Persistence;

namespace AttendanceSystem.Infrastructure.Security;

/// <summary>Validates server-issued JWT authorization claims against the current stored user state.</summary>
public static class SessionValidation
{
    public static bool ClaimsMatchCurrentUser(AppUser user, string? roleClaim, IEnumerable<string> tokenPermissions)
    {
        if (!string.Equals(roleClaim, user.Role, StringComparison.Ordinal)) return false;
        var storedPermissions = (UserRoleNames.IsAdmin(user.Role) ? [] : AppPermissions.ParseStored(user.PermissionsJson))
            .OrderBy(x => x, StringComparer.Ordinal).ToArray();
        var presentedPermissions = tokenPermissions.OrderBy(x => x, StringComparer.Ordinal).ToArray();
        return presentedPermissions.SequenceEqual(storedPermissions, StringComparer.Ordinal);
    }
}
