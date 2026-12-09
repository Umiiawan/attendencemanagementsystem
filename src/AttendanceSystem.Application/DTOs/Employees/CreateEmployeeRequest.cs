using System.ComponentModel.DataAnnotations;

namespace AttendanceSystem.Application.DTOs.Employees;

public sealed record CreateEmployeeRequest
{
    [Required, StringLength(50, MinimumLength = 1)]
    public string EmpCode { get; init; } = string.Empty;

    [Required, StringLength(100, MinimumLength = 1)]
    public string FullName { get; init; } = string.Empty;

    public Guid? DepartmentId { get; init; }
    public Guid? ShiftId { get; init; }
    public Guid? AccessLevelId { get; init; }
    public Guid? PunchPolicyId { get; init; }
}
