namespace AttendanceSystem.Infrastructure.Persistence;

public sealed class AppDoorDevice
{
    public Guid DoorId { get; set; }
    public Guid DeviceId { get; set; }
    public string Direction { get; set; } = "both";
    public AppDoor Door { get; set; } = null!;
}
