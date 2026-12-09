namespace AttendanceSystem.Infrastructure.Persistence;

public sealed class AppDoor
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string LockType { get; set; } = "fail_secure";
    public string Status { get; set; } = "locked";
    public ICollection<AppDoorDevice> DeviceLinks { get; set; } = new List<AppDoorDevice>();
}
