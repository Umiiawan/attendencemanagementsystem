namespace AttendanceSystem.Application.DTOs.Auth;

/// <summary>Authentication response. Subscription/licensing details are deliberately absent.</summary>
public sealed record LoginResponse(string Token, DateTime ExpiresAt, UserDto User);
