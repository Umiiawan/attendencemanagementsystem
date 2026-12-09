namespace AttendanceSystem.Application.DTOs.Employees;

public sealed record EmployeeCredentialDto(
    Guid Id,
    Guid EmployeeId,
    Guid DeviceId,
    string CredentialType,
    string? TemplateRef,
    string Status,
    DateTime EnrolledAt);
