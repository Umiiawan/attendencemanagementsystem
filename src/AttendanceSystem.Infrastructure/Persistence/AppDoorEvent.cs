namespace AttendanceSystem.Infrastructure.Persistence;

public sealed class AppDoorEvent
{
    public Guid Id { get; set; }
    public Guid? EmployeeId { get; set; }
    public Guid? DoorId { get; set; }
    public Guid? DeviceId { get; set; }
    public DateTimeOffset EventTime { get; set; }
    // granted | denied | opened | closed | forced | held_open | emergency_unlock
    public string Result { get; set; } = "denied";
    public string? Reason { get; set; }
    public string? Direction { get; set; }
    public string? VendorEventId { get; set; }
    /// <summary>Deterministic deduplication identity for this device event.</summary>
    public string? EventKey { get; set; }
    public string? RawPayload { get; set; }
    public DateTimeOffset? AcknowledgedAt { get; set; }
    public Guid? AcknowledgedBy { get; set; }
    public string? ResolutionNotes { get; set; }
}

public sealed class AppEmployeeDeviceSync
{
    public Guid Id { get; set; }
    public Guid EmployeeId { get; set; }
    public Guid DeviceId { get; set; }
    public string Status { get; set; } = "pending"; // pending | synced | failed | unsupported | mapped (local inbound identity)
    public DateTimeOffset? LastAttemptAt { get; set; }
    public DateTimeOffset? LastSuccessAt { get; set; }
    public string? LastError { get; set; }
    public string? LastErrorCode { get; set; }
    public string? DeviceUserId { get; set; }
    public DateTimeOffset? CredentialsSyncedAt { get; set; }
}
