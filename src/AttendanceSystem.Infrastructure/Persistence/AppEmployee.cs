namespace AttendanceSystem.Infrastructure.Persistence;

public sealed class AppEmployee
{
    public Guid Id { get; set; }
    public string EmpCode { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public Guid? DepartmentId { get; set; }
    public Guid? ShiftId { get; set; }
    public Guid? AccessLevelId { get; set; }
    public Guid? PunchPolicyId { get; set; }
    public string Status { get; set; } = "active";
    public DateOnly? JoinedAt { get; set; }
    public DateTime CreatedAt { get; set; }
    public string? PhotoStorageKey { get; set; }
    public string? PhotoContentType { get; set; }
    public long? PhotoSizeBytes { get; set; }
    public AppDepartment? Department { get; set; }
    public AppShift? Shift { get; set; }
    public AppAccessLevel? AccessLevel { get; set; }
    public AppPunchPolicy? PunchPolicy { get; set; }
}
