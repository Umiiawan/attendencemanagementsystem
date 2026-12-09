namespace AttendanceSystem.Infrastructure.Persistence;

public sealed class AppDepartment
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;
    public Guid? DefaultPunchPolicyId { get; set; }
    public AppPunchPolicy? DefaultPunchPolicy { get; set; }
}
