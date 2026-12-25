using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.NetworkInformation;
using System.Reactive;
using System.Reactive.Linq;
using System.Reactive.Subjects;
using System.Threading;
using System.Threading.Tasks;
using NetChange = AttendanceSystem.Application.Common.Network.NetworkChange;
using NetChangeKind = AttendanceSystem.Application.Common.Network.NetworkChangeKind;
using INetworkInterfaceMonitor = AttendanceSystem.Application.Common.Network.INetworkInterfaceMonitor;
using NetworkInterfaceInfo = AttendanceSystem.Application.Common.Network.NetworkInterfaceInfo;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AttendanceSystem.Infrastructure.Network;

public class NetworkInterfaceMonitor : BackgroundService, INetworkInterfaceMonitor
{
    private readonly ILogger<NetworkInterfaceMonitor> _logger;
    private readonly Subject<NetChange> _changes = new();
    private readonly PeriodicInterfaceScanner _scanner;

    public IObservable<NetChange> Changes => _changes.AsObservable();

    public NetworkInterfaceMonitor(ILogger<NetworkInterfaceMonitor> logger)
    {
        _logger = logger;
        _scanner = new PeriodicInterfaceScanner(logger, 60000, 3000);
        _scanner.Changes.Subscribe(change => _changes.OnNext(change));
    }

    public IReadOnlyList<NetworkInterfaceInfo> GetActiveInterfaces()
        => NetworkInterface.GetAllNetworkInterfaces()
            .Where(ni => ni.OperationalStatus == OperationalStatus.Up)
            .Select(ni => new NetworkInterfaceInfo(ni))
            .ToArray();

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await _scanner.StartAsync(stoppingToken);
        await Task.Delay(Timeout.Infinite, stoppingToken);
    }

    public new void Dispose()
    {
        _scanner.Dispose();
        _changes.Dispose();
        GC.SuppressFinalize(this);
    }
}

public sealed class PeriodicInterfaceScanner : IDisposable
{
    private readonly ILogger _logger;
    private readonly Timer _timer;
    private readonly int _refreshIntervalMs;
    private readonly int _debounceMs;
    private readonly Subject<NetChange> _changes = new();
    private IReadOnlyDictionary<string, NetworkInterfaceInfo> _previous = new Dictionary<string, NetworkInterfaceInfo>();

    public IObservable<NetChange> Changes => _changes.AsObservable();

    public PeriodicInterfaceScanner(ILogger logger, int refreshIntervalMs, int debounceMs)
    {
        _logger = logger;
        _refreshIntervalMs = refreshIntervalMs;
        _debounceMs = debounceMs;
        _timer = new Timer(_ => ScanOnce(), null, refreshIntervalMs, refreshIntervalMs);
    }

    public async Task StartAsync(CancellationToken token)
    {
        await Task.Delay(_debounceMs, token);
        _previous = GetCurrentInterfaces();
    }

    private void ScanOnce()
    {
        var current = GetCurrentInterfaces();
        foreach (var (id, currentInfo) in current)
        {
            if (!_previous.ContainsKey(id))
            {
                _changes.OnNext(new NetChange(NetChangeKind.InterfaceAdded, id));
            }
            else if ((!currentInfo.IPv4Addresses.SequenceEqual(_previous[id].IPv4Addresses) || !currentInfo.IPv4PrefixLengths.SequenceEqual(_previous[id].IPv4PrefixLengths)))
            {
                _changes.OnNext(new NetChange(NetChangeKind.AddressChanged, id));
            }
        }

        foreach (var id in _previous.Keys.Where(id => !current.ContainsKey(id)))
        {
            _changes.OnNext(new NetChange(NetChangeKind.InterfaceRemoved, id));
        }

        _previous = current;
    }

    private static IReadOnlyDictionary<string, NetworkInterfaceInfo> GetCurrentInterfaces()
        => NetworkInterface.GetAllNetworkInterfaces()
            .Where(ni => ni.OperationalStatus == OperationalStatus.Up)
            .Select(ni => new NetworkInterfaceInfo(ni))
            .ToDictionary(info => info.Id);

    public void Dispose()
    {
        _timer.Dispose();
        _changes.Dispose();
    }
}
