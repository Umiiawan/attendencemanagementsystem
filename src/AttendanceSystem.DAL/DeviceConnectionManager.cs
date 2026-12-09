using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
namespace AttendanceSystem.DAL;
public sealed class DeviceConnectionManager(IDeviceDriverFactory factory,ILogger<DeviceConnectionManager> logger):IDeviceConnectionManager
{
 private readonly ConcurrentDictionary<Guid,ConnectedDevice> _connected=new();
 private readonly ConcurrentDictionary<Guid,SemaphoreSlim> _locks=new();
 public async Task<(ConnectedDevice? Device,string Message)> GetOrConnectAsync(Guid deviceId,string brand,DeviceConnection connection,CancellationToken ct)
 {
  if(_connected.TryGetValue(deviceId,out var active)&&active.Connection==connection&&string.Equals(active.Driver.Brand,brand,StringComparison.OrdinalIgnoreCase))return(active,"Connected device session reused.");
  var gate=_locks.GetOrAdd(deviceId,_=>new SemaphoreSlim(1,1));await gate.WaitAsync(ct);
  try{if(_connected.TryGetValue(deviceId,out active)&&active.Connection==connection&&string.Equals(active.Driver.Brand,brand,StringComparison.OrdinalIgnoreCase))return(active,"Connected device session reused.");_connected.TryRemove(deviceId,out _);var driver=factory.Create(brand);var check=await driver.TestConnectionAsync(connection,ct);if(!check.Connected)return(null,check.Message);var connected=new ConnectedDevice(driver,connection);_connected[deviceId]=connected;logger.LogDebug("Device {DeviceId} connection initialized",deviceId);return(connected,check.Message);}
  finally{gate.Release();}
 }
 public void Invalidate(Guid deviceId)=>_connected.TryRemove(deviceId,out _);
}
