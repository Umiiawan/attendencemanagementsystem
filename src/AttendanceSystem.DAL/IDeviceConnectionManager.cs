namespace AttendanceSystem.DAL;
public interface IDeviceConnectionManager
{
 Task<(ConnectedDevice? Device,string Message)> GetOrConnectAsync(Guid deviceId,string brand,DeviceConnection connection,CancellationToken cancellationToken);
 void Invalidate(Guid deviceId);
}
