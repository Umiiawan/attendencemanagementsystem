using AttendanceSystem.Application.DTOs.Devices;

namespace AttendanceSystem.DAL;

/// <summary>Explicit opt-in registration for a reviewed vendor SDK bridge. Implementations are supplied
/// by trusted application composition, not loaded from arbitrary disk paths or device responses.
/// A missing SDK must never be registered as a functional driver.</summary>
public interface IDeviceDriverRegistration
{
    string ProtocolBrand { get; }
    bool IsAvailable { get; }
    DeviceCapability Capabilities { get; }
    IDeviceDriver Create();
}

public static class DeferredDeviceProtocols
{
    public static string? Blocker(string brand) => brand.Trim().ToLowerInvariant() switch
    {
        "anviz" => "Choose Anviz Local Web API, or obtain the licensed native SDK, ABI and model firmware documentation.",
        "suprema" => "Choose BioStar 2 New Local API, or obtain the licensed native SDK with supported architecture and model firmware.",
        "essl" => "Requires model-specific local eSSL protocol or authorized eBioserver WSDL and complete transaction/result schema.",
        "realtime" => "Requires the offline Realsoft/Biometrics SDK package, model and firmware mapping, local event API and licensing terms.",
        "nitgen" => "Requires the terminal-specific Nitgen Access Manager SDK, ABI, log format, credentials and deployment rights.",
        "am" or "oem" or "am/oem" => "Verify the underlying communication protocol; physical manufacturer cannot be derived from branding or open ports.",
        _ => null
    };
}
