using AttendanceSystem.Application.Common;
using AttendanceSystem.Application.DTOs.Events;
namespace AttendanceSystem.Application.Services;
public interface IEventQueryService
{
 Task<PagedResult<AuditLogDto>> AuditAsync(Guid? userId,string? action,DateTimeOffset? from,DateTimeOffset? to,int page,int pageSize,CancellationToken ct);
 Task<PagedResult<DoorEventDto>> DoorEventsAsync(Guid? doorId,Guid? employeeId,string? result,DateTimeOffset? from,DateTimeOffset? to,int page,int pageSize,CancellationToken ct);
 Task<PagedResult<AlarmDto>> AlarmsAsync(bool acknowledged,int page,int pageSize,CancellationToken ct);
 Task<bool> AcknowledgeAlarmAsync(Guid id,Guid? userId,CancellationToken ct);
 Task<bool> ResolveAlarmAsync(Guid id,Guid? userId,string notes,CancellationToken ct);
}
