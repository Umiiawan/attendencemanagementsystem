using System.Collections.Concurrent;
using System.Diagnostics;
using AttendanceSystem.Application.DTOs.Devices;
using Microsoft.Extensions.Logging;

namespace AttendanceSystem.DAL;

public sealed class DeviceConnectionManager(IDeviceDriverFactory factory, ILogger<DeviceConnectionManager> logger) : IDeviceConnectionManager
{
    private readonly ConcurrentDictionary<Guid, ConnectedDevice> _connected = new();
    private readonly ConcurrentDictionary<Guid, SemaphoreSlim> _locks = new();

    public async Task<(ConnectedDevice? Device, string Message)> GetOrConnectAsync(Guid id, string brand, DeviceConnection connection, CancellationToken ct)
    {
        var gate = _locks.GetOrAdd(id, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct);
        try
        {
            if (_connected.TryGetValue(id, out var active) && active.Connection == connection &&
                string.Equals(active.Driver.Brand, brand, StringComparison.OrdinalIgnoreCase))
            {
                if (brand is not ("anviz-local" or "suprema-biostar2"))
                    return (active with { ProbeLatencyMs = null }, "Device driver reused; no new connection probe.");
                var timer = Stopwatch.StartNew();
                var check = await active.Driver.TestConnectionAsync(connection, ct);
                if (!check.Connected) throw new DeviceConnectionFailure(check.Code);
                return (active with { ProbeLatencyMs = timer.ElapsedMilliseconds }, check.Message);
            }
            Invalidate(id);
            var driver = factory.Create(brand);
            try
            {
                var timer = Stopwatch.StartNew();
                var check = await driver.TestConnectionAsync(connection, ct);
                if (!check.Connected) throw new DeviceConnectionFailure(check.Code);
                var connected = new ConnectedDevice(driver, connection) { ProbeLatencyMs = timer.ElapsedMilliseconds };
                _connected[id] = connected;
                logger.LogDebug("Device {DeviceId} connection initialized", id);
                return (connected, check.Message);
            }
            catch
            {
                (driver as IDisposable)?.Dispose();
                throw;
            }
        }
        finally { gate.Release(); }
    }

    public void Invalidate(Guid id)
    {
        if (_connected.TryRemove(id, out var active)) (active.Driver as IDisposable)?.Dispose();
    }
}

public sealed class DeviceConnectionFailure(DeviceErrorCode code) : Exception("Device connection failed.")
{
    public DeviceErrorCode Code { get; } = code;
}
