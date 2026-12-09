using System.ComponentModel.DataAnnotations;

namespace AttendanceSystem.Application.DTOs.Doors;

public sealed record UpdateDoorRequest
{
    [Required, StringLength(100, MinimumLength = 1)]
    public string Name { get; init; } = string.Empty;

    [Required, RegularExpression("^(fail_safe|fail_secure)$")]
    public string LockType { get; init; } = "fail_secure";
}
