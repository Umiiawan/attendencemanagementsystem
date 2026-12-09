using Microsoft.Extensions.DependencyInjection;

namespace AttendanceSystem.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        // Application services and validators are registered here as they are introduced.
        return services;
    }
}
