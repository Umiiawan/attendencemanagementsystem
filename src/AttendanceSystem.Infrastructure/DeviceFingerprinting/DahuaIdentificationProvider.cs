using System.Net;
using AttendanceSystem.Application.Common.Network;
using AttendanceSystem.Application.Common.Network.Discovery;
using AttendanceSystem.Application.DeviceFingerprinting;
using AttendanceSystem.Application.DTOs.Devices;
using AttendanceSystem.DAL;

namespace AttendanceSystem.Infrastructure.DeviceFingerprinting;

/// <summary>On-wire CGI verification, never a port/OUI-to-vendor assertion.</summary>
public sealed class DahuaIdentificationProvider(IDeviceDriverFactory factory) : IProtocolIdentificationProvider
{
    public string Protocol => "dahua-cgi";
    public string RegistrationBrand => "dahua";
    public IReadOnlyList<int> RelevantPorts => [80, 443, 8000, 8080];
    public bool SupportsAuthentication => true;
    public bool Supports(NetworkCandidate candidate) => candidate.ObservedOpenPorts.Any(RelevantPorts.Contains);

    public async Task<ProtocolIdentificationResult> IdentifyAsync(IPAddress address, int port, NetworkInterfaceInfo ni, CancellationToken ct)
    {
        var info = await ReadAsync(address, port, ni, null, null, ct);
        var metadata = info.Info;
        return new(Protocol, info.Succeeded, info.Succeeded ? null : info.Code.ToString(), info.Succeeded ? null : info.Message,
            metadata?.Manufacturer, metadata?.Model, metadata?.SerialNumber, metadata?.FirmwareVersion, null,
            info.Succeeded ? ["device-metadata:verified", "access-event-retrieval:adapter-supported"] : [],
            NeedsAuth(info) ? "CGI endpoint requires credentials; manufacturer and protocol are not yet verified." : null);
    }

    public async Task<AuthenticationOutcome> AuthenticateAsync(IPAddress address, int port, NetworkInterfaceInfo ni, DeviceAuthenticationCredentials credentials, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(credentials.Username) || string.IsNullOrEmpty(credentials.Password))
            return new(false, DeviceErrorCode.InvalidCredentials.ToString(), "Username and password are required.", Protocol, null, "Supply the device credentials.");
        var info = await ReadAsync(address, port, ni, credentials.Username, credentials.Password, ct);
        var m = info.Info;
        return new(info.Succeeded, info.Succeeded ? null : info.Code.ToString(), info.Succeeded ? null : info.Message, Protocol,
            m is null ? null : new(m.Manufacturer, m.Model, m.SerialNumber, m.FirmwareVersion, m.MacAddress),
            NeedsAuth(info) ? "Username/password was rejected." : null) { AccessEventsCapable = info.Succeeded };
    }

    private async Task<DeviceInfoResult> ReadAsync(IPAddress address, int port, NetworkInterfaceInfo ni, string? user, string? password, CancellationToken ct)
    {
        var driver = factory.Create(RegistrationBrand);
        using var lifetime = driver as IDisposable;
        var connection = new DeviceConnection(address.ToString(), port, port == 443 ? "https" : "http", user, password,
            TimeoutSeconds: 5, SourceAddress: ni.SourceFor(address)?.ToString());
        return await driver.GetInfoAsync(connection, ct);
    }
    private static bool NeedsAuth(DeviceInfoResult info) => info.Code is DeviceErrorCode.AuthenticationFailed or DeviceErrorCode.Forbidden;
}
