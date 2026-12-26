using AttendanceSystem.Application.DTOs.Attendance;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
namespace AttendanceSystem.Realtime.Hubs;
public interface IAttendanceClient { Task SnapshotAvailable(Guid attendanceLogId, Guid eventId); Task PunchReceived(AttendanceLogDto attendanceLog); Task SummaryUpdated(Guid employeeId,DateOnly date,Guid? eventId=null); }
[Authorize]
public sealed class AttendanceHub:RoleGroupHub<IAttendanceClient> { }
