using System;
using System.Collections.Generic;
using System.Net;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AttendanceSystem.Application.Common.Network;
using AttendanceSystem.Application.Common.Network.Discovery;
using AttendanceSystem.Application.DeviceFingerprinting;
using AttendanceSystem.Application.DTOs.Devices;
using AttendanceSystem.DAL;

namespace AttendanceSystem.Infrastructure.DeviceFingerprinting;

/// <summary>
/// Read-only ZKTeco TCP (port 4370) protocol identification, reusing the existing ZKTeco driver.
/// No communication key is guessed: a device that requires a key is reported as authentication-required.
/// </summary>
public class ZktecoIdentificationProvider(IDeviceDriverFactory driverFactory) : IProtocolIdentificationProvider
{
    public virtual string Protocol => "zkteco";
    public virtual string? RegistrationBrand => "zkteco";
    public virtual string RegistrationTransport(int port) => "tcp";
    public IReadOnlyList<int> RelevantPorts => new[] { 4370 };
    public bool SupportsAuthentication => true;

    public async Task<AuthenticationOutcome> AuthenticateAsync(
        IPAddress address, int port, NetworkInterfaceInfo @interface,
        DeviceAuthenticationCredentials credentials, CancellationToken cancellationToken)
    {
        if (!int.TryParse(credentials.CommunicationKey, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var key) || key < 0)
            return new AuthenticationOutcome(false, DeviceErrorCode.InvalidCredentials.ToString(), "Enter the confirmed numeric communication key (0 only if configured).", Protocol, null, null);
        var driver = driverFactory.Create("zkteco");
        var connection = new DeviceConnection(address.ToString(), port, RegistrationTransport(port), null, null, TimeoutSeconds: 5,
            CommunicationKey: credentials.CommunicationKey, SourceAddress: @interface.SourceFor(address)?.ToString());
        var result = await driver.GetInfoAsync(connection, cancellationToken);
        if (result.Succeeded && result.Info is not null)
        {
            return new AuthenticationOutcome(true, null, null, Protocol,
                new DeviceIdentityMetadata(result.Info.Manufacturer, result.Info.Model, result.Info.SerialNumber,
                    result.Info.FirmwareVersion, result.Info.MacAddress),
                null) { AttendanceCapable = RegistrationBrand is not null && driver.Capabilities.HasFlag(DeviceCapability.AttendanceEvents) };
        }
        var requiresAuth = result.Code == DeviceErrorCode.AuthenticationFailed;
        return new AuthenticationOutcome(false, result.Code.ToString(), result.Message, Protocol, null,
            requiresAuth ? "Communication key was rejected." : null);
    }

    public virtual bool Supports(NetworkCandidate candidate)
        => candidate.ObservedOpenPorts.Contains(4370) || candidate.ProtocolHints.Contains("zkteco-tcp");

    public async Task<ProtocolIdentificationResult> IdentifyAsync(
        IPAddress address, int port, NetworkInterfaceInfo @interface, CancellationToken cancellationToken)
    {
        var driver = driverFactory.Create("zkteco");
        var connection = new DeviceConnection(address.ToString(), port, RegistrationTransport(port), null, null, TimeoutSeconds: 5,
            CommunicationKey: null, SourceAddress: @interface.SourceFor(address)?.ToString());
        var result = await driver.GetInfoAsync(connection, cancellationToken);

        if (result.Succeeded && result.Info is not null)
        {
            return new ProtocolIdentificationResult(
                Protocol, true, null, null,
                result.Info.Manufacturer, result.Info.Model, result.Info.SerialNumber,
                result.Info.FirmwareVersion, result.Info.MacAddress,
                Capabilities(driver, verified: true), null);
        }

        var requiresAuth = result.Code == DeviceErrorCode.AuthenticationFailed;
        return new ProtocolIdentificationResult(
            Protocol, false, result.Code.ToString(), result.Message,
            null, null, null, null, null,
            Capabilities(driver, verified: false),
            requiresAuth ? "A numeric communication key is required." : null);
    }

    private IReadOnlyList<string> Capabilities(IDeviceDriver driver, bool verified)
    {
        var list = new List<string> { "connection-test:supported" };
        if (verified) list.Add("device-metadata:verified");
        if (RegistrationBrand is not null && driver.Capabilities.HasFlag(DeviceCapability.AttendanceEvents)) list.Add("attendance-retrieval:adapter-supported");
        if (driver.Capabilities.HasFlag(DeviceCapability.Health)) list.Add("connection-health:supported");
        return list;
    }
}

/// <summary>Explicit operator-selected UDP unicast metadata diagnostic. Never used by automatic
/// discovery or verified registration; UDP attendance transfer is intentionally not claimed.</summary>
public sealed class ZktecoUdpIdentificationProvider(IDeviceDriverFactory factory) : ZktecoIdentificationProvider(factory)
{
    public override string Protocol => "zkteco-udp";
    public override string? RegistrationBrand => null;
    public override string RegistrationTransport(int port) => "udp";
    public override bool Supports(NetworkCandidate candidate) => false;
}
