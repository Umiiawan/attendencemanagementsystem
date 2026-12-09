namespace AttendanceSystem.Application.DTOs.Devices;

/// <summary>Device administration view. Credentials are never part of this contract.</summary>
public sealed record DeviceDto(
    Guid Id,
    string Name,
    string Brand,
    string? Model,
    string? SerialNumber,
    string IpAddress,
    int Port,
    string Protocol,
    string Status,
    bool IsEnabled,
    string? TimeZone,
    int TimeoutSeconds,
    int SyncIntervalSeconds,
    string Capabilities,
    bool HasStoredCredentials,
    DateTime? LastConnectedAt,
    DateTime? LastSeenAt,
    DateTimeOffset? LastSyncAt,
    string? LastError,
    string? SyncCursor);
