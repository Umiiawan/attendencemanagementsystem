namespace AttendanceSystem.Infrastructure.Persistence;

public sealed class AppUser
{
    public Guid Id { get; set; }
    public string Username { get; set; } = string.Empty;
    public string PasswordHash { get; set; } = string.Empty;
    public string Role { get; set; } = string.Empty;
    /// <summary>JSON array of explicit permission IDs for the User role. Admin is implicit-all.</summary>
    public string PermissionsJson { get; set; } = "[]";
    public string? LegacyRole { get; set; }
    public string? FullName { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime? LastLoginAt { get; set; }
    public DateTime CreatedAt { get; set; }
    /// <summary>Bumped on password reset/deactivation; older tokens stop validating.</summary>
    public int TokenVersion { get; set; }
}
