using AttendanceSystem.DAL.Drivers;
using Microsoft.Extensions.Logging;

namespace AttendanceSystem.DAL;

public sealed class DeviceDriverFactory(ILoggerFactory loggerFactory, IEnumerable<IDeviceDriverRegistration>? registrations = null) : IDeviceDriverFactory
{
    private static string? CanonicalBrand(string brand) => brand.Trim().ToLowerInvariant() switch
    {
        "hikvision" or "hikvision-isapi" => "hikvision",
        "zkteco" or "zkteco-sdk" => "zkteco",
        "dahua" or "dahua-cgi" => "dahua",
        "suprema-biostar2" => "suprema-biostar2",
        "anviz-local" => "anviz-local",
        _ => null
    };

    public IDeviceDriver Create(string brand) => CanonicalBrand(brand) switch
    {
        "hikvision" => new HikvisionDriver(loggerFactory.CreateLogger<HikvisionDriver>()),
        "zkteco" => new ZKTecoDriver(loggerFactory.CreateLogger<ZKTecoDriver>()),
        "dahua" => new DahuaCgiDriver(loggerFactory.CreateLogger<DahuaCgiDriver>()),
        "suprema-biostar2" => new BioStar2Driver(loggerFactory.CreateLogger<BioStar2Driver>()),
        "anviz-local" => new AnvizLocalDriver(loggerFactory.CreateLogger<AnvizLocalDriver>()),
        _ => CreateRegistered(brand)
    };

    private IDeviceDriverRegistration? FindRegistration(string brand) => registrations?.SingleOrDefault(r =>
        r.IsAvailable && r.Capabilities != AttendanceSystem.Application.DTOs.Devices.DeviceCapability.None &&
        string.Equals(r.ProtocolBrand, brand.Trim(), StringComparison.OrdinalIgnoreCase));

    private IDeviceDriver CreateRegistered(string brand)
    {
        var registration = FindRegistration(brand);
        if (registration is null)
            throw new NotSupportedException(DeferredDeviceProtocols.Blocker(brand) ?? "No implemented adapter for the requested device brand.");
        var driver = registration.Create();
        if (!string.Equals(driver.Brand, registration.ProtocolBrand, StringComparison.OrdinalIgnoreCase) || driver.Capabilities != registration.Capabilities)
        {
            (driver as IDisposable)?.Dispose();
            throw new NotSupportedException("Registered adapter does not match its declared protocol and capabilities.");
        }
        return driver;
    }

    public bool IsKnownBrand(string brand) => CanonicalBrand(brand) is not null || FindRegistration(brand) is not null;
}
