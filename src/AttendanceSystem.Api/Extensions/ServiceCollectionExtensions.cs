using AttendanceSystem.Application;
using AttendanceSystem.DAL;
using AttendanceSystem.Infrastructure;

namespace AttendanceSystem.Api.Extensions;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddAttendanceSystem(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddApplication();
        services.AddInfrastructure(configuration);
        services.AddDal();

        return services;
    }
}
