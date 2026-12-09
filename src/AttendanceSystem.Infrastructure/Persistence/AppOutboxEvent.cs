namespace AttendanceSystem.Infrastructure.Persistence;

public static class OutboxEventFactory
{
    private static readonly System.Text.Json.JsonSerializerOptions JsonOptions = new(System.Text.Json.JsonSerializerDefaults.Web);

    public static AppOutboxEvent Create<T>(string eventType, T payload)
        => Create(eventType, _ => payload);

    public static AppOutboxEvent Create<T>(string eventType, Func<Guid, T> payloadFactory)
    {
        var now = DateTimeOffset.UtcNow;
        var id = Guid.NewGuid();
        return new AppOutboxEvent
        {
            Id = id, EventType = eventType, Payload = System.Text.Json.JsonSerializer.Serialize(payloadFactory(id), JsonOptions),
            CreatedAt = now, NextAttemptAt = now, RetryCount = 0, Status = "pending"
        };
    }
}

public sealed class AppOutboxEvent
{
    public Guid Id { get; set; }
    public string EventType { get; set; } = string.Empty;
    public string Payload { get; set; } = "{}";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? ProcessedAt { get; set; }
    public int RetryCount { get; set; }
    public string Status { get; set; } = "pending";
    public DateTimeOffset NextAttemptAt { get; set; }
    public string? LastError { get; set; }
}

public sealed class AppInstallationState
{
    public int Id { get; set; }
    public DateTimeOffset? BootstrapCompletedAt { get; set; }
    public DateTimeOffset? LastObservedUtc { get; set; }
}
