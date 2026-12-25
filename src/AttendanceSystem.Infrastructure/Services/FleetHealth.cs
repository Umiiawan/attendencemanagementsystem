using AttendanceSystem.Application.DTOs.Devices;
using AttendanceSystem.Infrastructure.Persistence;

namespace AttendanceSystem.Infrastructure.Services;

public static class FleetHealth
{
    public static bool IsMiddleware(string brand) => brand is "anviz-local" or "suprema-biostar2";
    public static DeviceErrorCode Error(AppDevice device) => Enum.TryParse<DeviceErrorCode>(device.LastErrorCode, out var code) ? code : DeviceErrorCode.None;
    public static string Status(AppDevice device) => !device.IsEnabled ? "disabled" : Error(device) switch
    {
        DeviceErrorCode.AuthenticationFailed or DeviceErrorCode.InvalidCredentials => "auth-failed",
        DeviceErrorCode.NetworkUnreachable or DeviceErrorCode.Timeout => "offline",
        _ => device.Status == "error" ? "degraded" : device.Status == "online" ? "online" : "offline"
    };
    public static string Recovery(DeviceErrorCode code, string brand) => code switch
    {
        DeviceErrorCode.None => "No recorded error.",
        DeviceErrorCode.AuthenticationFailed or DeviceErrorCode.InvalidCredentials => "Verify stored credentials and device permissions.",
        DeviceErrorCode.Forbidden => "The device denied permission; verify the configured account privileges.",
        DeviceErrorCode.NetworkUnreachable or DeviceErrorCode.Timeout => IsMiddleware(brand)
            ? "Check the local middleware service, endpoint, trusted TLS and LAN connectivity."
            : "Check device power, LAN address, subnet and protocol port.",
        DeviceErrorCode.UnsupportedOperation or DeviceErrorCode.MissingSdk or DeviceErrorCode.UnsupportedPlatform or DeviceErrorCode.IncompatibleFirmware => "Check the documented adapter, model, firmware and required local SDK.",
        DeviceErrorCode.InvalidResponse => "Check the device or middleware protocol version and response compatibility.",
        _ => "Review device configuration and retry after resolving the issue."
    };
}
