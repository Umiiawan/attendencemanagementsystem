using System.ComponentModel.DataAnnotations;

namespace AttendanceSystem.Application.DTOs.Devices;

public sealed record UpdateDeviceRequest
{
    [Required, StringLength(100, MinimumLength = 1)] public string Name { get; init; } = string.Empty;
    [Required, StringLength(50, MinimumLength = 1)] public string Brand { get; init; } = string.Empty;
    [StringLength(50)] public string? Model { get; init; }
    [StringLength(100)] public string? SerialNumber { get; init; }
    [Required, StringLength(253, MinimumLength = 1)] public string IpAddress { get; init; } = string.Empty;
    [Range(1, 65535)] public int Port { get; init; }
    [Required, StringLength(30, MinimumLength = 1)] public string Protocol { get; init; } = string.Empty;
    [StringLength(100)] public string? TimeZone { get; init; }
    [Range(1, 120)] public int TimeoutSeconds { get; init; } = 5;
    [Range(1, 3600)] public int SyncIntervalSeconds { get; init; } = 30;
    public bool IsEnabled { get; init; } = true;
    /// <summary>Write-only. Omit to keep the stored credentials.</summary>
    public DeviceCredentialsRequest? Credentials { get; init; }
}
