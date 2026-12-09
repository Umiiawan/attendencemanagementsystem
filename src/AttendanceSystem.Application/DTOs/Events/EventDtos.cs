namespace AttendanceSystem.Application.DTOs.Events;
public sealed record AuditLogDto(Guid Id,Guid? UserId,string Action,string? EntityType,Guid? EntityId,string? Details,string? IpAddress,DateTime CreatedAt);
public sealed record DoorEventDto(Guid Id,Guid? EmployeeId,string? EmployeeName,Guid? DoorId,string? DoorName,Guid? DeviceId,string? DeviceName,DateTimeOffset EventTime,string Result,string? Reason,DateTimeOffset? AcknowledgedAt,Guid? AcknowledgedBy)
{ public Guid? EventId { get; init; } }
public sealed record AlarmDto(Guid Id,Guid? DoorId,string? DoorName,Guid? DeviceId,string? DeviceName,DateTimeOffset EventTime,string Result,string? Reason,DateTimeOffset? AcknowledgedAt,Guid? AcknowledgedBy)
{ public Guid? EventId { get; init; } }
