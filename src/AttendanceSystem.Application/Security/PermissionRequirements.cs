namespace AttendanceSystem.Application.Security;

public static class PermissionGroups
{
    public static string[] ForClaims(string? role, IEnumerable<string> permissions)
    {
        if (UserRoleNames.IsAdmin(role))
            return AppPermissions.All.Select(AppPermissions.GroupName).ToArray();
        return AppPermissions.Normalize(permissions).Select(AppPermissions.GroupName).ToArray();
    }
}
