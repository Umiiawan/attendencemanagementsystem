namespace AttendanceSystem.Infrastructure.Persistence;

public sealed class AppDeviceNotification
{
    public Guid Id { get; set; }
    public Guid? DeviceId { get; set; }
    public string? DeviceName { get; set; }
    public string Category { get; set; } = string.Empty;
    public string Severity { get; set; } = "info";
    public string Title { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; }
    public Guid? EventId { get; set; }
    public DateTimeOffset? ResolvedAt { get; set; }
    public DateTimeOffset? AcknowledgedAt { get; set; }
    public Guid? AcknowledgedBy { get; set; }
    public string? DedupKey { get; set; }
}

public sealed class AppDeviceNotificationRead
{
    public Guid NotificationId { get; set; }
    public Guid UserId { get; set; }
    public DateTimeOffset ReadAt { get; set; }
}

public sealed class AppDiscoverySetting
{
    public int Id { get; set; }
    public bool AutoDiscoveryEnabled { get; set; } = true;
    public bool ScanOnStartup { get; set; } = true;
    public bool ScanOnNetworkChanges { get; set; } = true;
    public bool PeriodicDiscoveryEnabled { get; set; } = true;
    public int PeriodicIntervalSeconds { get; set; } = 60;
    /// <summary>JSON array of network interface identifiers explicitly authorized by the administrator.</summary>
    public string AuthorizedInterfaceIds { get; set; } = "[]";
    public DateTimeOffset UpdatedAt { get; set; }
    public DateTimeOffset? LastCompletedScanAt { get; set; }
    public string LastScanState { get; set; } = "Idle";
    public int LastScanResultCount { get; set; }
}

public sealed class AppImagePrivacySetting
{
    public int Id { get; set; }
    public bool SnapshotCollectionEnabled { get; set; }
    public int SnapshotRetentionDays { get; set; } = 30;
    public DateTimeOffset UpdatedAt { get; set; }
}

public sealed class AppAttendanceSnapshot
{
    public Guid Id { get; set; }
    public Guid AttendanceLogId { get; set; }
    public Guid? EmployeeId { get; set; }
    public Guid? DeviceId { get; set; }
    public string StorageKey { get; set; } = string.Empty;
    public string? SourceUrl { get; set; }
    public int Attempts { get; set; }
    public DateTimeOffset? NextAttemptAt { get; set; }
    public string ContentType { get; set; } = string.Empty;
    public DateTimeOffset CapturedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}
