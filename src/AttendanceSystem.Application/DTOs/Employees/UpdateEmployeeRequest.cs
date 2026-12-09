using System.ComponentModel.DataAnnotations;

namespace AttendanceSystem.Application.DTOs.Employees;

public sealed record UpdateEmployeeRequest
{
    [Required, StringLength(100, MinimumLength = 1)]
    public string FullName { get; init; } = string.Empty;

    public Guid? DepartmentId { get; init; }
    public Guid? ShiftId { get; init; }
    public Guid? AccessLevelId { get; init; }
    public Guid? PunchPolicyId { get; init; }
}
