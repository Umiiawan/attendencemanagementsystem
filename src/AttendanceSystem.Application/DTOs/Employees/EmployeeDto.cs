namespace AttendanceSystem.Application.DTOs.Employees;

public sealed record EmployeeDto(
    Guid Id,
    string EmpCode,
    string FullName,
    Guid? DepartmentId,
    string? DepartmentName,
    Guid? ShiftId,
    string? ShiftName,
    Guid? AccessLevelId,
    string? AccessLevelName,
    Guid? PunchPolicyId,
    string? PunchPolicyName,
    string Status,
    DateOnly? JoinedAt,
    bool HasPhoto,
    string? PhotoUrl,
    DateTime? PhotoUpdatedAt,
    string? PhotoContentType);
