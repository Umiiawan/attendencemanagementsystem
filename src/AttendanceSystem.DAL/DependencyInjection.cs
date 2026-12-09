using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace AttendanceSystem.DAL;

public static class DependencyInjection
{
    public static IServiceCollection AddDal(this IServiceCollection services)
    {
        services.TryAddSingleton<IDeviceDriverFactory, DeviceDriverFactory>();
        services.TryAddSingleton<IDeviceConnectionManager, DeviceConnectionManager>();
        return services;
    }
}
