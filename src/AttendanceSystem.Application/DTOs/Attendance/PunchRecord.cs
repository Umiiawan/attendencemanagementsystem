namespace AttendanceSystem.Application.DTOs.Attendance;
public sealed record PunchRecord(string EmployeeCode,DateTimeOffset PunchTime,string VerificationType="unknown",string Direction="unknown",Guid? DoorId=null,string? RawPayload=null,string? VendorEventId=null);
