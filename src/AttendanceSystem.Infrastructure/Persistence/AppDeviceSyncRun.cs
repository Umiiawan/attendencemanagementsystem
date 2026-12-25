namespace AttendanceSystem.Infrastructure.Persistence;

public sealed class AppDeviceSyncRun
{
    public Guid Id { get; set; }
    public Guid DeviceId { get; set; }
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset? CancelRequestedAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    public string Stage { get; set; } = "connecting";
    public string? Code { get; set; }
    public int? AttendanceStored { get; set; }
    public int? AccessStored { get; set; }
}
