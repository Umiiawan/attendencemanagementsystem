namespace AttendanceSystem.Application.DTOs.Employees;

public sealed record CredentialEnrollmentResult(
    Guid CredentialId,
    bool Succeeded,
    string Message,
    string Status,
    bool IsSupported);
