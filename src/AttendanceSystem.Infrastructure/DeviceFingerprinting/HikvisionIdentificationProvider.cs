using System;
using System.Collections.Generic;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using AttendanceSystem.Application.Common.Network;
using AttendanceSystem.Application.Common.Network.Discovery;
using AttendanceSystem.Application.DeviceFingerprinting;
using AttendanceSystem.Application.DTOs.Devices;
using AttendanceSystem.DAL;

namespace AttendanceSystem.Infrastructure.DeviceFingerprinting;

/// <summary>
/// Read-only Hikvision ISAPI protocol identification, reusing the existing Hikvision driver
/// (safe XML parsing, no redirects, TLS validation preserved, no credential guessing).
/// A generic HTTP server is rejected; an ISAPI XML response is required for verification.
/// </summary>
public sealed class HikvisionIdentificationProvider(IDeviceDriverFactory driverFactory) : IProtocolIdentificationProvider
{
    public string Protocol => "hikvision-isapi";
    public string RegistrationBrand => "hikvision";
    public IReadOnlyList<int> RelevantPorts => new[] { 80, 443, 8000, 8080 };
    public bool SupportsAuthentication => true;

    public async Task<AuthenticationOutcome> AuthenticateAsync(
        IPAddress address, int port, NetworkInterfaceInfo @interface,
        DeviceAuthenticationCredentials credentials, CancellationToken cancellationToken)
    {
        var driver = driverFactory.Create("hikvision");
        using var driverLifetime = driver as IDisposable;
        var scheme = port == 443 ? "https" : "http";
        var connection = new DeviceConnection(address.ToString(), port, scheme,
            credentials.Username, credentials.Password, TimeoutSeconds: 5,
            SourceAddress: @interface.SourceFor(address)?.ToString());
        var result = await driver.GetInfoAsync(connection, cancellationToken);

        if (result.Succeeded && result.Info is not null)
        {
            var hasIsapiMetadata = !string.IsNullOrWhiteSpace(result.Info.Model)
                || !string.IsNullOrWhiteSpace(result.Info.SerialNumber)
                || !string.IsNullOrWhiteSpace(result.Info.FirmwareVersion);
            if (!hasIsapiMetadata)
            {
                return new AuthenticationOutcome(false, DeviceErrorCode.InvalidResponse.ToString(),
                    "HTTP response did not contain ISAPI device metadata.", Protocol, null, null);
            }

            return new AuthenticationOutcome(true, null, null, Protocol,
                new DeviceIdentityMetadata(result.Info.Manufacturer ?? "Hikvision", result.Info.Model,
                    result.Info.SerialNumber, result.Info.FirmwareVersion, result.Info.MacAddress),
                null) { AttendanceCapable = IsAttendanceTerminal(result.Info) };
        }

        var requiresAuth = result.Code is DeviceErrorCode.AuthenticationFailed or DeviceErrorCode.Forbidden;
        return new AuthenticationOutcome(false, result.Code.ToString(), result.Message, Protocol, null,
            requiresAuth ? "Username/password was rejected." : null);
    }

    public bool Supports(NetworkCandidate candidate)
        => candidate.ObservedOpenPorts.Any(p => RelevantPorts.Contains(p))
        || candidate.ProtocolHints.Any(h => h is "http" or "https" or "http-alt");

    public async Task<ProtocolIdentificationResult> IdentifyAsync(
        IPAddress address, int port, NetworkInterfaceInfo @interface, CancellationToken cancellationToken)
    {
        var driver = driverFactory.Create("hikvision");
        using var driverLifetime = driver as IDisposable;
        var scheme = port == 443 ? "https" : "http";
        var connection = new DeviceConnection(address.ToString(), port, scheme, null, null, TimeoutSeconds: 5,
            SourceAddress: @interface.SourceFor(address)?.ToString());
        var result = await driver.GetInfoAsync(connection, cancellationToken);

        if (result.Succeeded && result.Info is not null)
        {
            // The driver reports success for any HTTP 200 with parseable XML. Identification must be
            // stricter: require ISAPI-specific device metadata so a generic HTTP/XML server is rejected.
            var hasIsapiMetadata = !string.IsNullOrWhiteSpace(result.Info.Model)
                || !string.IsNullOrWhiteSpace(result.Info.SerialNumber)
                || !string.IsNullOrWhiteSpace(result.Info.FirmwareVersion);
            if (!hasIsapiMetadata)
            {
                return new ProtocolIdentificationResult(
                    "hikvision-isapi", false, DeviceErrorCode.InvalidResponse.ToString(),
                    "HTTP response did not contain ISAPI device metadata.",
                    null, null, null, null, null,
                    Capabilities(driver, verified: false, attendanceTerminal: false), null);
            }

            return new ProtocolIdentificationResult(
                "hikvision-isapi", true, null, null,
                result.Info.Manufacturer ?? "Hikvision", result.Info.Model, result.Info.SerialNumber,
                result.Info.FirmwareVersion, result.Info.MacAddress,
                Capabilities(driver, verified: true, IsAttendanceTerminal(result.Info)), null);
        }

        var requiresAuth = result.Code is DeviceErrorCode.AuthenticationFailed or DeviceErrorCode.Forbidden;
        return new ProtocolIdentificationResult(
            "hikvision-isapi", false, result.Code.ToString(), result.Message,
            null, null, null, null, null,
            Capabilities(driver, verified: false, attendanceTerminal: false),
            requiresAuth ? "A username/password (Digest or Basic) is required." : null);
    }

    private static bool IsAttendanceTerminal(DeviceInfoDto info)
        => info.DeviceType?.Contains("AccessControl", StringComparison.OrdinalIgnoreCase) == true
           || info.DeviceType?.Contains("Attendance", StringComparison.OrdinalIgnoreCase) == true
           || info.Model?.StartsWith("DS-K1T", StringComparison.OrdinalIgnoreCase) == true;

    private static IReadOnlyList<string> Capabilities(IDeviceDriver driver, bool verified, bool attendanceTerminal)
    {
        var list = new List<string> { "connection-test:supported" };
        if (verified) list.Add("device-metadata:verified");
        if (attendanceTerminal && driver.Capabilities.HasFlag(DeviceCapability.AttendanceEvents)) list.Add("attendance-retrieval:adapter-supported");
        if (driver.Capabilities.HasFlag(DeviceCapability.DoorEvents)) list.Add("door-events:supported");
        if (driver.Capabilities.HasFlag(DeviceCapability.EmployeeSync)) list.Add("employee-sync:supported");
        if (driver.Capabilities.HasFlag(DeviceCapability.DoorControl)) list.Add("door-control:supported");
        return list;
    }
}
