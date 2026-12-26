namespace AttendanceSystem.Application.DTOs.Auth;

public sealed record UserDto(Guid Id, string Username, string Role, string? FullName, IReadOnlyList<string>? Permissions = null);
