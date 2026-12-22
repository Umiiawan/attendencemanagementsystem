namespace AttendanceSystem.Application.DTOs.Employees;

public sealed record EmployeePhotoDto(
    bool HasPhoto,
    string? PhotoUrl,
    DateTime? PhotoUpdatedAt,
    long? PhotoSizeBytes,
    string? ContentType);