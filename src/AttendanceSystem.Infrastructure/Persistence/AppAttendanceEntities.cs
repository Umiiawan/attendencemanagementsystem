namespace AttendanceSystem.Infrastructure.Persistence;
public sealed class AppAttendanceLog
{
    public Guid Id { get; set; }
    public Guid? EmployeeId { get; set; }
    public Guid? DeviceId { get; set; }
    public Guid? DoorId { get; set; }
    public DateTimeOffset PunchTime { get; set; }
    public string VerificationType { get; set; } = "unknown";
    public string Direction { get; set; } = "unknown";
    public bool IsProcessed { get; set; }
    public string? RawPayload { get; set; }
    /// <summary>Deterministic device event identity. Null for legacy rows imported before Phase 1.</summary>
    public string? EventKey { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public AppEmployee? Employee { get; set; }
}
public sealed class AppPunchPolicy { public Guid Id { get; set; } public string Name { get; set; } = ""; public string Type { get; set; } = "infinite"; public int DuplicateWindowSec { get; set; } = 60; public int? MaxPunchesPerDay { get; set; } public string IncompleteHandling { get; set; } = "mark_incomplete"; public int BreakDeductionMin { get; set; } public bool IsDefault { get; set; } }
public sealed class AppAttendanceSummary { public Guid Id { get; set; } public Guid EmployeeId { get; set; } public DateOnly Date { get; set; } public Guid? PolicyId { get; set; } public DateTimeOffset? FirstIn { get; set; } public DateTimeOffset? LastOut { get; set; } public int TotalWorkMinutes { get; set; } public int TotalBreakMinutes { get; set; } public int LateMinutes { get; set; } public int EarlyOutMinutes { get; set; } public int OvertimeMinutes { get; set; } public string Status { get; set; } = "present"; public DateTimeOffset ComputedAt { get; set; } public AppEmployee? Employee { get; set; } }
public sealed class AppAttendancePunchPair { public Guid Id { get; set; } public Guid SummaryId { get; set; } public int PairIndex { get; set; } public DateTimeOffset InTime { get; set; } public DateTimeOffset? OutTime { get; set; } public int? DurationMinutes { get; set; } public bool IsBreak { get; set; } }
public sealed class AppUnmatchedDeviceEvent
{
    public Guid Id { get; set; }
    public Guid DeviceId { get; set; }
    public string EventKey { get; set; } = "";
    public string EmployeeCode { get; set; } = "";
    public DateTimeOffset PunchTime { get; set; }
    public string VerificationType { get; set; } = "unknown";
    public string Direction { get; set; } = "unknown";
    public Guid? DoorId { get; set; }
    public string? RawPayload { get; set; }
    public DateTimeOffset ReceivedAt { get; set; }
    public DateTimeOffset? ResolvedAt { get; set; }
    public Guid? ResolvedEmployeeId { get; set; }
}
