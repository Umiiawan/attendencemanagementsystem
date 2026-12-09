using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
namespace AttendanceSystem.Realtime.Hubs;
public interface IDeviceStatusClient { Task DeviceStatusChanged(Guid deviceId,string status,Guid? eventId=null); Task DeviceError(Guid deviceId,string message,Guid? eventId=null); Task LicenseStatusChanged(string status,int daysRemaining,Guid? eventId=null); }
[Authorize(Policy="AnyRole")]
public sealed class DeviceStatusHub:RoleGroupHub<IDeviceStatusClient> { }
