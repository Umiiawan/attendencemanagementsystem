using AttendanceSystem.DAL.Drivers;
using Microsoft.Extensions.Logging;

namespace AttendanceSystem.DAL;

public sealed class DeviceDriverFactory(ILoggerFactory loggerFactory) : IDeviceDriverFactory
{
    public IDeviceDriver Create(string brand)
    {
        var normalized = brand.Trim().ToLowerInvariant();
        if (normalized is "hikvision" or "hikvision-isapi") return new HikvisionDriver(loggerFactory.CreateLogger<HikvisionDriver>());
        if (normalized is "zkteco" or "zkteco-sdk") return new ZKTecoDriver(loggerFactory.CreateLogger<ZKTecoDriver>());
        throw new NotSupportedException($"Device brand '{brand}' is not supported.");
    }

    public bool IsKnownBrand(string brand) => brand.Trim().ToLowerInvariant() is "hikvision" or "hikvision-isapi" or "zkteco" or "zkteco-sdk";
}
