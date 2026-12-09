namespace AttendanceSystem.Application.DTOs.Auth;

/// <summary>Subscription state computed on the backend at login time. Contains no credential or license secret.</summary>
public sealed record LoginLicenseSummary(
    string Status,
    int DaysRemaining,
    bool IsReadOnly,
    bool IsExpired,
    bool InGrace,
    bool RequiresActivation,
    DateTimeOffset? ExpiresAt,
    int WarningDays,
    int GraceDays,
    string? Message);

public sealed record LoginResponse(string Token, DateTime ExpiresAt, UserDto User, LoginLicenseSummary? License = null);
