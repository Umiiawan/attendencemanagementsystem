using System.ComponentModel.DataAnnotations;

namespace AttendanceSystem.Application.DTOs.Auth;

public sealed record ChangePasswordRequest
{
    [Required, StringLength(256, MinimumLength = 1)]
    public string OldPassword { get; init; } = string.Empty;

    [Required, StringLength(256, MinimumLength = 8)]
    public string NewPassword { get; init; } = string.Empty;
}
