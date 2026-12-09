namespace AttendanceSystem.Infrastructure.Persistence;

/// <summary>
/// Owner-controlled subscription for this installation. One row (id = 1). Persisted in PostgreSQL, so it
/// survives restarts, reboots, upgrades, repairs and backup/restore; no reinstall silently resets the term.
/// </summary>
public sealed class AppSubscription
{
    public int Id { get; set; } = 1;
    public DateTimeOffset ActivatedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? LastRenewedAt { get; set; }
    public int RenewalCount { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>
/// One row per applied owner credential submission. The request id is the primary key and gives idempotency:
/// replaying a submission returns the stored outcome instead of extending the term again.
/// </summary>
public sealed class AppSubscriptionEvent
{
    public Guid RequestId { get; set; }
    public string Kind { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset PreviousExpiresAt { get; set; }
    public DateTimeOffset NewExpiresAt { get; set; }
    public Guid? ActorUserId { get; set; }
    public string? IpAddress { get; set; }
}
