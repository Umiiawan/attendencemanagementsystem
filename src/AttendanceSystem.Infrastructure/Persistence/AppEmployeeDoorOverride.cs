namespace AttendanceSystem.Infrastructure.Persistence;

public sealed class AppEmployeeDoorOverride
{
    public Guid Id { get; set; }
    public Guid EmployeeId { get; set; }
    public Guid DoorId { get; set; }
    public bool Allowed { get; set; }
    public DateTimeOffset? ValidFrom { get; set; }
    public DateTimeOffset? ValidTo { get; set; }
    public string? Reason { get; set; }
}
