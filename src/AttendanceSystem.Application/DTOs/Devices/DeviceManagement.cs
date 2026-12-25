using System.ComponentModel.DataAnnotations;

namespace AttendanceSystem.Application.DTOs.Devices;

[Flags]
public enum DeviceCapability
{
    None = 0,
    ConnectionTest = 1 << 0,
    DeviceInfo = 1 << 1,
    AttendanceEvents = 1 << 2,
    DoorEvents = 1 << 3,
    EmployeeSync = 1 << 4,
    CardCredential = 1 << 5,
    PinCredential = 1 << 6,
    FingerprintEnrollment = 1 << 7,
    FaceEnrollment = 1 << 8,
    AccessScheduleSync = 1 << 9,
    DoorControl = 1 << 10,
    Health = 1 << 11
}

/// <summary>Stable machine-readable outcome codes shared by drivers, services and the API.</summary>
public enum DeviceErrorCode
{
    None = 0,
    UnsupportedOperation,
    UnsupportedPlatform,
    MissingSdk,
    NotImplemented,
    AuthenticationFailed,
    Forbidden,
    Timeout,
    NetworkUnreachable,
    InvalidResponse,
    IncompatibleFirmware,
    InvalidCredentials,
    Rejected,
    DeviceBusy,
    Canceled
}

public sealed record DeviceInfoDto(string? Manufacturer, string? Model, string? SerialNumber, string? FirmwareVersion,
    string? DeviceType, string? MacAddress, string? RawSummary);

public sealed record DeviceDiagnosticsDto(Guid DeviceId, string Brand, bool Connected, DeviceErrorCode Code,
    string Message, int? HttpStatusCode, DeviceInfoDto? Info, string Capabilities, DateTimeOffset CheckedAt);

public sealed record DeviceCredentialsRequest
{
    [StringLength(100)] public string? Username { get; init; }
    /// <summary>Write-only. Omit to keep the stored value; send an empty string to clear it.</summary>
    [StringLength(200)] public string? Password { get; init; }
    [StringLength(200)] public string? CommunicationKey { get; init; }
}

public sealed record DeviceCredentialsDto(Guid DeviceId, bool HasUsername, bool HasPassword, bool HasCommunicationKey,
    DateTimeOffset? UpdatedAt);

public sealed record DeviceSyncStatusDto(Guid DeviceId, string Status, DateTimeOffset? LastSyncAt, DateTimeOffset? LastAttemptAt,
    int ConsecutiveFailures, DateTimeOffset? NextAttemptAt, string? LastError, DeviceErrorCode LastErrorCode, string? Cursor);

public sealed record DeviceSyncRequest
{
    /// <summary>When true the caller must also pass Confirm=true; manual sync is a privileged operation.</summary>
    public bool Confirm { get; init; }
    [StringLength(200)] public string? Reason { get; init; }
}

public sealed record DeviceSyncResultDto(Guid DeviceId, bool Succeeded, DeviceErrorCode Code, string Message,
    int PunchesStored, int DoorEventsStored, int Quarantined, int EmployeesSynced, DateTimeOffset CompletedAt)
{
    public int AttendanceDuplicates { get; init; }
    public int PendingQuarantine { get; init; }
    public int RecoveredQuarantine { get; init; }
}

public sealed record SetDeviceEnabledRequest(bool Enabled);
public sealed record SetDeviceScheduleRequest(bool Enabled, [property: Range(1, 3600)] int IntervalSeconds);

/// <summary>Direct device-door command. Requires an explicit confirmation and a reason, and is fully audited.</summary>
public sealed record DeviceDoorCommandRequest
{
    [Range(0, 255)] public int DoorIndex { get; init; }
    [Range(1, 300)] public int Seconds { get; init; } = 5;
    public bool Confirm { get; init; }
    [StringLength(200)] public string? Reason { get; init; }
}

public sealed record DeviceEmployeeSyncRequest
{
    public IReadOnlyList<Guid>? EmployeeIds { get; init; }
    public IReadOnlyList<Guid>? DeviceIds { get; init; }
    public bool IncludeCredentials { get; init; } = true;
    public bool Confirm { get; init; }
    [StringLength(200)] public string? Reason { get; init; }
}

public sealed record DeviceEmployeeSyncItem(Guid EmployeeId, string EmpCode, Guid DeviceId, string DeviceName,
    bool Succeeded, DeviceErrorCode Code, string Message);
public sealed record DeviceEmployeeSyncResultDto(IReadOnlyList<DeviceEmployeeSyncItem> Items, DateTimeOffset CompletedAt)
{
    public int Succeeded => Items.Count(x => x.Succeeded);
    public int Failed => Items.Count(x => !x.Succeeded);
}
