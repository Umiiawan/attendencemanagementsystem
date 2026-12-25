namespace AttendanceSystem.Application.Services;
using AttendanceSystem.Application.DTOs.Attendance;
public interface IPunchProcessor
{
    Task<int> ProcessRangeAsync(DateOnly from, DateOnly to, Guid? employeeId, CancellationToken cancellationToken);
    Task<int> StoreAndProcessAsync(Guid deviceId, IReadOnlyList<PunchRecord> punches, CancellationToken cancellationToken);
    Task<PunchIngestionResult> StoreAndProcessDetailedAsync(Guid deviceId, IReadOnlyList<PunchRecord> punches, CancellationToken cancellationToken);
    Task<int> ReprocessQuarantinedAsync(CancellationToken cancellationToken);
    Task<bool> MapQuarantinedEventAsync(Guid eventId, Guid employeeId, CancellationToken cancellationToken);
}

public sealed record PunchIngestionResult(int Imported, int Duplicates, int NewQuarantine, int PendingQuarantine, int RecoveredQuarantine)
{
    public IReadOnlyDictionary<string, int> UnresolvedReasons { get; init; } = new Dictionary<string, int>();
}
