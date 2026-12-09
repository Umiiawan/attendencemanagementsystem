namespace AttendanceSystem.Api.Events;

public sealed class OutboxOptions
{
    public int PollIntervalMilliseconds { get; set; } = 1000;
    public int BatchSize { get; set; } = 25;
    public int MaxRetries { get; set; } = 8;
    public int RetentionDays { get; set; } = 30;
}
