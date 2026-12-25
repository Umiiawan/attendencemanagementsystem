using System.Net;
using AttendanceSystem.Application.Common.Network;
using AttendanceSystem.Application.Common.Network.Discovery;
using AttendanceSystem.Application.DeviceFingerprinting;
using AttendanceSystem.Application.DTOs.Devices;
using AttendanceSystem.DAL;
using AttendanceSystem.DAL.Drivers;

namespace AttendanceSystem.Infrastructure.DeviceFingerprinting;

// A protected API response is a hint, not proof of manufacturer. No credentials get sent during discovery.
// Registration requires the operator's credentials and a single visible device (otherwise use manual setup).
public abstract class LocalMiddlewareIdentificationProvider(IDeviceDriverFactory factory) : IProtocolIdentificationProvider
{
    public abstract string Protocol { get; }
    public string RegistrationBrand => Protocol;
    public string RegistrationTransport(int port) => "https";
    public abstract IReadOnlyList<int> RelevantPorts { get; }
    public bool SupportsAuthentication => true;
    public bool Supports(NetworkCandidate candidate) => candidate.ObservedOpenPorts.Any(RelevantPorts.Contains);
    private static DeviceConnection Connection(IPAddress address, int port, NetworkInterfaceInfo ni, string? username, string? password) =>
        new(address.ToString(), port, "https", username, password, SourceAddress: ni.SourceFor(address)?.ToString());

    public async Task<ProtocolIdentificationResult> IdentifyAsync(IPAddress address, int port, NetworkInterfaceInfo ni, CancellationToken ct)
    {
        var driver = factory.Create(Protocol);
        using var lifetime = driver as IDisposable;
        var c = Connection(address,port,ni,null,null);
        var auth = driver switch
        {
            BioStar2Driver bio => await bio.ProbeAuthenticationAsync(c,ct),
            AnvizLocalDriver anviz => await anviz.ProbeAuthenticationAsync(c,ct),
            _ => false
        };
        return new(Protocol,false,auth ? "AuthenticationFailed" : "IdentificationInconclusive",null,null,null,null,null,null,[],
            auth ? "Protected local middleware endpoint; authenticate with the configured local service credentials to verify." : null);
    }
    public async Task<AuthenticationOutcome> AuthenticateAsync(IPAddress address,int port,NetworkInterfaceInfo ni,DeviceAuthenticationCredentials credentials,CancellationToken ct)
    {
        var driver = factory.Create(Protocol);
        using var lifetime = driver as IDisposable;
        var result = await driver.GetInfoAsync(Connection(address,port,ni,credentials.Username,credentials.Password),ct);
        var info = result.Info;
        return new(result.Succeeded,result.Succeeded ? null : result.Code.ToString(),result.Succeeded ? null : result.Message,Protocol,
            info is null ? null : new(info.Manufacturer,info.Model,info.SerialNumber,info.FirmwareVersion,info.MacAddress),null)
        {
            AttendanceCapable = result.Succeeded && driver.Capabilities.HasFlag(DeviceCapability.AttendanceEvents),
            AccessEventsCapable = result.Succeeded && driver.Capabilities.HasFlag(DeviceCapability.DoorEvents)
        };
    }
}
public sealed class BioStar2IdentificationProvider(IDeviceDriverFactory factory) : LocalMiddlewareIdentificationProvider(factory)
{
    public override string Protocol => "suprema-biostar2";
    public override IReadOnlyList<int> RelevantPorts => [443];
}
public sealed class AnvizLocalIdentificationProvider(IDeviceDriverFactory factory) : LocalMiddlewareIdentificationProvider(factory)
{
    public override string Protocol => "anviz-local";
    public override IReadOnlyList<int> RelevantPorts => [5011];
}
