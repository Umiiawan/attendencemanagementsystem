namespace AttendanceSystem.DAL;

public sealed record DeviceConnection(
    string IpAddress,
    int Port,
    string Protocol,
    string? Username,
    string? Password,
    int TimeoutSeconds = 5,
    string? TimeZone = null,
    string? CommunicationKey = null,
    string? SourceAddress = null,
    string? VendorDeviceId = null,
    string? PinnedAddress = null);

public sealed record DeviceConnectionCheck(bool Connected, string Message, int? HttpStatusCode,
    AttendanceSystem.Application.DTOs.Devices.DeviceErrorCode Code = AttendanceSystem.Application.DTOs.Devices.DeviceErrorCode.None);

public sealed record DeviceDriverOperationResult(bool Succeeded, string Message, bool IsSupported = true,
    AttendanceSystem.Application.DTOs.Devices.DeviceErrorCode Code = AttendanceSystem.Application.DTOs.Devices.DeviceErrorCode.None);

public sealed record DeviceEnrollmentResult(
    bool Succeeded,
    string Message,
    string? TemplateRef,
    bool IsSupported = true,
    AttendanceSystem.Application.DTOs.Devices.DeviceErrorCode Code = AttendanceSystem.Application.DTOs.Devices.DeviceErrorCode.None);

public sealed record ConnectedDevice(IDeviceDriver Driver, DeviceConnection Connection)
{
    public long? ProbeLatencyMs { get; init; }
}
