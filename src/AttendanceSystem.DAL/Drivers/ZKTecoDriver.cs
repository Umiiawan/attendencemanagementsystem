using AttendanceSystem.Application.DTOs.Devices;
using Microsoft.Extensions.Logging;

namespace AttendanceSystem.DAL.Drivers;

/// <summary>
/// ZKTeco integration point. The vendor SDK (zkemkeeper / PullSDK) is a Windows COM/x86-x64 component and is
/// NOT redistributed with this repository. Every operation reports the precise reason it cannot run; nothing
/// returns a simulated success. Required SDK files and registration steps are documented in
/// docs/hardware-compatibility.md.
/// </summary>
public sealed class ZKTecoDriver(ILogger<ZKTecoDriver> logger) : IDeviceDriver
{
    public string Brand => "zkteco";
    public bool SupportsCredentialEnrollment => false;
    public DeviceCapability Capabilities => DeviceCapability.None;

    private DeviceDriverOperationResult Unavailable(string operation)
    {
        var (code, message) = OperatingSystem.IsWindows()
            ? (DeviceErrorCode.MissingSdk, $"ZKTeco {operation} is unavailable: the vendor SDK (zkemkeeper/PullSDK) is not installed. See docs/hardware-compatibility.md.")
            : (DeviceErrorCode.UnsupportedPlatform, $"ZKTeco {operation} requires Windows and the vendor SDK; this host is {Environment.OSVersion.Platform}.");
        logger.LogWarning("ZKTeco {Operation} rejected: {Code}", operation, code);
        return new DeviceDriverOperationResult(false, message, IsSupported: false, code);
    }

    public Task<DeviceConnectionCheck> TestConnectionAsync(DeviceConnection connection, CancellationToken cancellationToken)
    {
        var outcome = Unavailable("connection test");
        return Task.FromResult(new DeviceConnectionCheck(false, outcome.Message, null, outcome.Code));
    }

    public Task<DeviceInfoResult> GetInfoAsync(DeviceConnection connection, CancellationToken cancellationToken)
        => Task.FromResult(DeviceInfoResult.Unsupported(Unavailable("device information").Message));

    public Task<DeviceDriverOperationResult> SyncAsync(DeviceConnection connection, CancellationToken cancellationToken)
        => Task.FromResult(Unavailable("synchronization"));

    public Task<DevicePunchPullResult> PullPunchesAsync(DeviceConnection connection, DateTimeOffset since, CancellationToken cancellationToken)
    {
        var outcome = Unavailable("attendance retrieval");
        return Task.FromResult(new DevicePunchPullResult(false, outcome.Message, Array.Empty<DevicePunch>(), false, outcome.Code));
    }

    public Task<DeviceEventPullResult> PullAccessEventsAsync(DeviceConnection connection, DateTimeOffset since, CancellationToken cancellationToken)
    {
        var outcome = Unavailable("access event retrieval");
        return Task.FromResult(new DeviceEventPullResult(false, outcome.Message, Array.Empty<DeviceAccessEvent>(), outcome.Code, false));
    }

    public Task<DeviceDriverOperationResult> UnlockAsync(DeviceConnection connection, int doorIndex, int seconds, CancellationToken cancellationToken)
        => Task.FromResult(Unavailable("door control"));

    public Task<DeviceDriverOperationResult> LockAsync(DeviceConnection connection, int doorIndex, CancellationToken cancellationToken)
        => Task.FromResult(Unavailable("door control"));

    public Task<DeviceDoorStatusResult> GetDoorStatusAsync(DeviceConnection connection, int doorIndex, CancellationToken cancellationToken)
    {
        var outcome = Unavailable("door status");
        return Task.FromResult(new DeviceDoorStatusResult(false, outcome.Message, outcome.Code, null));
    }

    public Task<DeviceEnrollmentResult> EnrollAsync(DeviceConnection connection, string employeeCode, string credentialType, CancellationToken cancellationToken)
    {
        var outcome = Unavailable("credential enrollment");
        return Task.FromResult(new DeviceEnrollmentResult(false, outcome.Message, null, false, outcome.Code));
    }

    public Task<DeviceDriverOperationResult> SyncEmployeeAccessAsync(DeviceConnection connection, string employeeCode, Guid? accessLevelId, CancellationToken cancellationToken)
        => Task.FromResult(Unavailable("employee synchronization"));

    public Task<DeviceDriverOperationResult> SyncEmployeeAsync(DeviceConnection connection, DeviceUserRecord user, CancellationToken cancellationToken)
        => Task.FromResult(Unavailable("employee synchronization"));

    public Task<DeviceDriverOperationResult> SyncCardAsync(DeviceConnection connection, DeviceCardRecord card, CancellationToken cancellationToken)
        => Task.FromResult(Unavailable("card synchronization"));
}
