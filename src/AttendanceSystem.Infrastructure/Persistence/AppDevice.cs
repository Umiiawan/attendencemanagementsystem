namespace AttendanceSystem.Infrastructure.Persistence;

public sealed class AppDevice
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Brand { get; set; } = string.Empty;
    public string? Model { get; set; }
    public string? SerialNumber { get; set; }
    public string IpAddress { get; set; } = string.Empty;
    public int Port { get; set; }
    public string Protocol { get; set; } = string.Empty;
    public string Status { get; set; } = "offline";
    public bool IsEnabled { get; set; } = true;
    public string? TimeZone { get; set; }
    public int TimeoutSeconds { get; set; } = 5;
    public bool ScheduledSyncEnabled { get; set; } = true;
    public DateTimeOffset? LastAttendanceSyncAt { get; set; }
    public long? ConnectionLatencyMs { get; set; }
    public string? FirmwareVersion { get; set; }
    public int SyncIntervalSeconds { get; set; } = 30;
    /// <summary>Last capability set reported by the driver (comma separated names). Informational only.</summary>
    public string? Capabilities { get; set; }
    public string? CredentialsEncrypted { get; set; }
    public DateTimeOffset? CredentialsUpdatedAt { get; set; }
    public DateTime? LastConnectedAt { get; set; }
    public DateTime? LastSeenAt { get; set; }
    public DateTimeOffset? LastSyncAt { get; set; }
    public DateTimeOffset? LastAttemptAt { get; set; }
    public int ConsecutiveFailures { get; set; }
    public DateTimeOffset? NextAttemptAt { get; set; }
    public string? LastError { get; set; }
    public string? LastErrorCode { get; set; }
    public string ConfigJson { get; set; } = "{}";
    /// <summary>Vendor/opaque synchronization cursor persisted across worker restarts.</summary>
    public string? SyncCursor { get; set; }
}
