using AttendanceSystem.Application.DTOs.Events;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
namespace AttendanceSystem.Realtime.Hubs;
public interface IDoorEventsClient { Task DoorEventReceived(DoorEventDto doorEvent); Task AlarmRaised(AlarmDto alarm); Task DoorStatusChanged(Guid doorId,string status,Guid? eventId=null); }
[Authorize(Policy="AnyRole")]
public sealed class DoorEventsHub:RoleGroupHub<IDoorEventsClient> { }
