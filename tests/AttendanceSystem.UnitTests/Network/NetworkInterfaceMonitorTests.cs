using System;
using System.Linq;
using System.Net.NetworkInformation;
using System.Threading;
using System.Threading.Tasks;
using AttendanceSystem.Application.Common.Network;
using AttendanceSystem.Infrastructure.Network;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace AttendanceSystem.UnitTests.Network;

public class NetworkInterfaceMonitorTests : IDisposable
{
    private readonly NetworkInterfaceMonitor _monitor;
    private bool _disposed;

    public NetworkInterfaceMonitorTests()
    {
        _monitor = new NetworkInterfaceMonitor(NullLogger<NetworkInterfaceMonitor>.Instance);
    }

    [Fact]
    public void GetActiveInterfaces_ReturnsNonEmptyCollection()
    {
        var interfaces = _monitor.GetActiveInterfaces();
        Assert.NotEmpty(interfaces);
    }

    [Fact]
    public void Changes_ObservableIsSubscribable()
    {
        // Verify the Changes observable is set up and does not throw on subscribe
        using var subscription = _monitor.Changes.Subscribe(_ => { });
        Assert.NotNull(subscription);
    }

    [Fact]
    public void GetActiveInterfaces_ReturnsRealOsInterfaces()
    {
        var interfaces = _monitor.GetActiveInterfaces();
        // At minimum the loopback or a real interface should be present on any dev machine
        Assert.NotEmpty(interfaces);
        // Every interface must have a valid Id
        foreach (var ni in interfaces)
            Assert.False(string.IsNullOrWhiteSpace(ni.Id));
    }

    public void Dispose()
    {
        if (!_disposed)
        {
            _monitor.Dispose();
            GC.SuppressFinalize(this);
            _disposed = true;
        }
    }
}
