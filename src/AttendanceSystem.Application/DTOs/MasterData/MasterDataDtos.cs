using System.ComponentModel.DataAnnotations;

namespace AttendanceSystem.Application.DTOs.MasterData;

public sealed record DepartmentDto(Guid Id, string Name, bool IsActive, Guid? DefaultPunchPolicyId, int EmployeeCount);
public sealed record SaveDepartmentRequest
{
    [Required, StringLength(100, MinimumLength = 1)] public string Name { get; init; } = string.Empty;
    public Guid? DefaultPunchPolicyId { get; init; }
    public bool IsActive { get; init; } = true;
}

public sealed record ShiftDto(Guid Id, string Name, TimeOnly StartTime, TimeOnly EndTime, int GraceMinutes,
    string? WorkingDays, Guid? HolidayCalendarId, int BreakMinutes, int HalfDayThresholdMinutes, bool IsActive,
    bool IsOvernight, int EmployeeCount);
public sealed record SaveShiftRequest
{
    [Required, StringLength(50, MinimumLength = 1)] public string Name { get; init; } = string.Empty;
    [Required] public TimeOnly StartTime { get; init; }
    [Required] public TimeOnly EndTime { get; init; }
    [Range(0, 720)] public int GraceMinutes { get; init; }
    /// <summary>Comma separated day numbers (0=Sunday). Empty means every day is a working day.</summary>
    [StringLength(20)] public string? WorkingDays { get; init; }
    public Guid? HolidayCalendarId { get; init; }
    [Range(0, 1440)] public int BreakMinutes { get; init; }
    [Range(0, 1440)] public int HalfDayThresholdMinutes { get; init; }
    public bool IsActive { get; init; } = true;
}

public sealed record UserDto(Guid Id, string Username, string FullName, string Role, bool IsActive,
    DateTime? LastLoginAt, DateTime CreatedAt, IReadOnlyList<string> Permissions);
public sealed record CreateUserRequest
{
    [Required, StringLength(50, MinimumLength = 3)] public string Username { get; init; } = string.Empty;
    [Required, StringLength(100, MinimumLength = 1)] public string FullName { get; init; } = string.Empty;
    [Required] public string Role { get; init; } = "user";
    [Required] public string Password { get; init; } = string.Empty;
    /// <summary>Explicit permissions for the User role. Ignored for Admin; deny-by-default when omitted.</summary>
    public IReadOnlyList<string>? Permissions { get; init; }
}
public sealed record UpdateUserRequest
{
    [Required, StringLength(100, MinimumLength = 1)] public string FullName { get; init; } = string.Empty;
    [Required] public string Role { get; init; } = "user";
    public bool IsActive { get; init; } = true;
    /// <summary>Explicit permissions for the User role. Omitted/null preserves existing User permissions.</summary>
    public IReadOnlyList<string>? Permissions { get; init; }
}
public sealed record ResetPasswordRequest
{
    [Required] public string NewPassword { get; init; } = string.Empty;
}

public static class UserRoles
{
    public const string Admin = "admin";
    public const string User = "user";
    public static readonly string[] All = [Admin, User];
    public static string Normalize(string? role) => role?.Trim().ToLowerInvariant() ?? string.Empty;
}
