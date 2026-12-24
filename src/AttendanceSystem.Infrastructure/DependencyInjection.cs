using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using AttendanceSystem.Application.Licensing;
using AttendanceSystem.Application.Abstractions;
using AttendanceSystem.Application.Services;
using AttendanceSystem.Application.Settings;
using AttendanceSystem.Infrastructure.Licensing;
using AttendanceSystem.Infrastructure.Persistence;
using AttendanceSystem.Infrastructure.Services;
using AttendanceSystem.Infrastructure.Realtime;
using AttendanceSystem.Application.Abstractions;
using AttendanceSystem.Application.DTOs.Images;
using AttendanceSystem.Application.DTOs.Notifications;
using AttendanceSystem.Application.Common.Network;
using AttendanceSystem.Application.Common.Network.Discovery;
using AttendanceSystem.Application.DeviceDiscovery;
using AttendanceSystem.Infrastructure.Network;
using AttendanceSystem.Application.Time;
using AttendanceSystem.Infrastructure.Time;
using AttendanceSystem.Infrastructure.Security;
using AttendanceSystem.Application.Access;
using AttendanceSystem.DAL;
using Microsoft.EntityFrameworkCore;

namespace AttendanceSystem.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddDbContext<AppDbContext>(options =>
            options.UseNpgsql(configuration.GetConnectionString("Default")));
        services.AddScoped<IAppDbContext>(provider => provider.GetRequiredService<AppDbContext>());
        services.AddHttpContextAccessor();
        services.AddScoped<IAuthService, AuthService>();
        services.AddScoped<IDeviceService, DeviceService>();
        services.AddScoped<IDoorService, DoorService>();
        services.AddScoped<IEmployeeService, EmployeeService>();
        services.AddScoped<IAttendanceService, AttendanceService>();
        services.AddScoped<IPunchProcessor, PunchProcessor>();
        services.AddScoped<IAccessLevelService, AccessLevelService>();
        services.AddScoped<IReportService, ReportService>();
        services.AddScoped<ISchedulingService, SchedulingService>();
        services.AddScoped<IEventQueryService, EventQueryService>();
        services.AddScoped<ILicenseService, LicenseService>();
        services.AddScoped<ILicenseManagementService, LicenseService>();
        services.AddScoped<AttendanceSystem.Application.Licensing.IOwnerSubscriptionService, AttendanceSystem.Infrastructure.Licensing.OwnerSubscriptionService>();
        services.AddScoped<AttendanceSystem.Application.Licensing.IOnboardingService, AttendanceSystem.Infrastructure.Licensing.OnboardingService>();
        services.AddScoped<IAuditService, AuditService>();
        services.AddScoped<ISystemSettingsService, SystemSettingsService>();
        services.AddSingleton<IDeviceCredentialProtector>(provider => new DeviceCredentialProtector(
            provider.GetRequiredService<IConfiguration>(),
            provider.GetRequiredService<Microsoft.Extensions.Hosting.IHostEnvironment>(),
            provider.GetRequiredService<ILogger<DeviceCredentialProtector>>()));
        services.AddScoped<DeviceCredentialResolver>();
        services.AddScoped<ILicenseEnforcement, AttendanceSystem.Infrastructure.Licensing.LicenseEnforcementService>();
        services.AddScoped<IAccessDecisionService, AccessDecisionService>();
        services.AddScoped<DoorEventIngestionService>();
        services.AddScoped<DeviceSyncService>();
        services.AddScoped<EmployeeDeviceSyncService>();
        services.AddSingleton<IDeviceNetworkPolicy, DeviceNetworkPolicy>();
        services.AddScoped<SetupStateService>();
        services.AddScoped<DiagnosticsService>();
        services.AddScoped<BackupService>();
        services.AddScoped<IDeviceNotificationService, DeviceNotificationService>();
        services.AddScoped<IDiscoverySettingsService, DiscoverySettingsService>();
        services.AddScoped<IImagePrivacySettingsService, ImagePrivacySettingsService>();
        services.AddScoped<IAttendanceSnapshotService, AttendanceSnapshotService>();
        services.AddScoped<IDeviceRealtimeNotifier, DeviceRealtimeNotifier>();
        services.AddScoped<IEmployeePhotoStorage, EmployeePhotoStorage>();
        services.AddSingleton<NetworkInterfaceMonitor>();
        services.AddSingleton<INetworkInterfaceMonitor>(provider => provider.GetRequiredService<NetworkInterfaceMonitor>());
        services.AddHostedService(provider => provider.GetRequiredService<NetworkInterfaceMonitor>());
        services.AddSingleton<IDiscoveryProvider, BoundedNetworkDiscovery>();
        services.AddSingleton<IDiscoveryCoordinator, DiscoveryCoordinator>();
        services.AddSingleton<INeighborTableProvider, NeighborTableProvider>();
        services.AddScoped<IKnownDeviceAddressProvider, RegisteredDeviceAddressProvider>();
        services.AddSingleton<AttendanceSystem.Infrastructure.Security.LoginAttemptLimiter>();
        services.AddSingleton<AttendanceSystem.Infrastructure.Security.ActivationRequestLimiter>();
        services.AddSingleton<AttendanceSystem.Infrastructure.Security.OwnerActivationLimiter>();
        services.AddScoped<IInstallationTimeZone, InstallationTimeZone>();
        services.AddScoped<IDepartmentService, DepartmentService>();
        services.AddScoped<IShiftService, ShiftService>();
        services.AddScoped<IUserService, UserService>();
        services.AddScoped<AdministratorBootstrapService>();
        services.AddScoped<InstallationStatusService>();
        services.AddSingleton<IPasswordHasher, BcryptPasswordHasher>();
        return services;
    }
}
