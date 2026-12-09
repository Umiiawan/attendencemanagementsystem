using AttendanceSystem.Application.DTOs.Devices;

namespace AttendanceSystem.DAL;

/// <summary>
/// Hardware abstraction. Every operation reports an explicit, machine-readable outcome; an unimplemented
/// or unsupported capability must never return success.
/// </summary>
public interface IDeviceDriver
{
    string Brand { get; }
    bool SupportsCredentialEnrollment { get; }
    /// <summary>Static capability set for this driver/build. Runtime firmware limits may reduce it further.</summary>
    DeviceCapability Capabilities { get; }

    Task<DeviceConnectionCheck> TestConnectionAsync(DeviceConnection connection, CancellationToken cancellationToken);
    Task<DeviceInfoResult> GetInfoAsync(DeviceConnection connection, CancellationToken cancellationToken);
    Task<DeviceDriverOperationResult> SyncAsync(DeviceConnection connection, CancellationToken cancellationToken);
    Task<DevicePunchPullResult> PullPunchesAsync(DeviceConnection connection, DateTimeOffset since, CancellationToken cancellationToken);
    Task<DeviceEventPullResult> PullAccessEventsAsync(DeviceConnection connection, DateTimeOffset since, CancellationToken cancellationToken);
    Task<DeviceDriverOperationResult> UnlockAsync(DeviceConnection connection, int doorIndex, int seconds, CancellationToken cancellationToken);
    Task<DeviceDriverOperationResult> LockAsync(DeviceConnection connection, int doorIndex, CancellationToken cancellationToken);
    Task<DeviceDoorStatusResult> GetDoorStatusAsync(DeviceConnection connection, int doorIndex, CancellationToken cancellationToken);
    Task<DeviceEnrollmentResult> EnrollAsync(DeviceConnection connection, string employeeCode, string credentialType, CancellationToken cancellationToken);
    Task<DeviceDriverOperationResult> SyncEmployeeAccessAsync(DeviceConnection connection, string employeeCode, Guid? accessLevelId, CancellationToken cancellationToken);
    Task<DeviceDriverOperationResult> SyncEmployeeAsync(DeviceConnection connection, DeviceUserRecord user, CancellationToken cancellationToken);
    Task<DeviceDriverOperationResult> SyncCardAsync(DeviceConnection connection, DeviceCardRecord card, CancellationToken cancellationToken);
}

public sealed record DeviceUserRecord(string EmployeeCode, string FullName, int? DoorRight = null, string? ValidFrom = null, string? ValidTo = null);
public sealed record DeviceCardRecord(string EmployeeCode, string CardNumber);
public sealed record DeviceInfoResult(bool Succeeded, string Message, DeviceErrorCode Code, DeviceInfoDto? Info)
{
    public static DeviceInfoResult Unsupported(string message) => new(false, message, DeviceErrorCode.UnsupportedOperation, null);
}
public sealed record DeviceDoorStatusResult(bool Succeeded, string Message, DeviceErrorCode Code, string? Status);
