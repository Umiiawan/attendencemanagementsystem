using AttendanceSystem.Application.DeviceDiscovery;
using AttendanceSystem.DAL;
using AttendanceSystem.Infrastructure;
using AttendanceSystem.Infrastructure.Network;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace AttendanceSystem.UnitTests.DeviceDiscovery;

public sealed class BackgroundDiscoveryDependencyInjectionTests
{
    [Fact]
    public async Task DiscoveryHostedService_UsesValidatedProviderWithoutCapturingScopedDependencies()
    {
        // Real infrastructure registrations, including DbContext, settings, notifications,
        // shared coordinator and monitor. No host start, database connection or network scan.
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
        {
            DisableDefaults = true,
            EnvironmentName = Environments.Development
        });
        builder.Configuration["ConnectionStrings:Default"] = "Host=127.0.0.1;Database=unused_di_test;Username=unused";
        builder.Services.AddLogging();
        builder.Services.AddSignalR();
        builder.Services.AddInfrastructure(builder.Configuration);
        builder.Services.AddDal();
        builder.Services.AddHostedService<BackgroundDiscoveryService>();

        await using var provider = builder.Services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateScopes = true,
            ValidateOnBuild = true
        });
        Assert.Throws<InvalidOperationException>(() => provider.GetRequiredService<IDiscoverySettingsService>());
        var hosted = provider.GetServices<IHostedService>().ToArray();
        Assert.Single(hosted.OfType<BackgroundDiscoveryService>());
        Assert.Single(hosted.OfType<NetworkInterfaceMonitor>());
        await using var first = provider.CreateAsyncScope();
        await using var second = provider.CreateAsyncScope();
        Assert.NotSame(first.ServiceProvider.GetRequiredService<IDiscoverySettingsService>(),
            second.ServiceProvider.GetRequiredService<IDiscoverySettingsService>());
    }
}
