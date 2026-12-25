using System.ComponentModel.DataAnnotations;

namespace AttendanceSystem.Application.DTOs.Attendance;

public sealed record AttendanceDailyDto(Guid SummaryId, Guid EmployeeId, string EmployeeCode, string EmployeeName,
    Guid? DepartmentId, string? Department, DateOnly Date, DateTimeOffset? FirstIn, DateTimeOffset? LastOut,
    int WorkMinutes, int BreakMinutes, int LateMinutes, int EarlyOutMinutes, int OvertimeMinutes, string Status,
    string? EmployeePhotoUrl, bool EmployeeHasPhoto, string? EmployeePhotoContentType);
public sealed record AttendanceLogDto(Guid Id, Guid? EmployeeId, string? EmployeeCode, string? EmployeeName,
    Guid? DeviceId, Guid? DoorId, DateTimeOffset PunchTime, string VerificationType, string Direction, bool IsProcessed)
{
    public Guid? EventId { get; init; }
    public string? DepartmentName { get; init; }
    public string? DeviceName { get; init; }
    public string? EmployeePhotoUrl { get; init; }
    public bool EmployeeHasPhoto { get; init; }
    public string? EmployeePhotoContentType { get; init; }
    public string? SnapshotUrl { get; init; }
    public string? AttendanceStatus { get; init; }
    public string? ShiftName { get; init; }
}
public sealed record PunchPairDto(int Index, DateTimeOffset InTime, DateTimeOffset? OutTime, int? DurationMinutes, bool IsBreak);
public sealed record AttendanceSummaryDetailDto(AttendanceDailyDto Summary, IReadOnlyList<PunchPairDto> Pairs);
public sealed record AttendanceMonthlyRowDto(Guid EmployeeId, string EmployeeCode, string EmployeeName, Guid? DepartmentId,
    string? Department, int RecordedDays, int PresentDays, int AbsentDays, int LateDays, int IncompleteDays, int HalfDayDays,
    int HolidayDays, int WorkMinutes, int BreakMinutes, int LateMinutes, int EarlyOutMinutes, int OvertimeMinutes);

public sealed record AttendanceMonthlyDto(int Year, int Month, IReadOnlyList<AttendanceMonthlyRowDto> Rows, int Total);

public sealed record AttendanceDayDto(DateOnly Date, string Status, DateTimeOffset? FirstIn, DateTimeOffset? LastOut,
    int WorkMinutes, int BreakMinutes, int LateMinutes, int EarlyOutMinutes, int OvertimeMinutes);

public sealed record AttendanceCalendarDto(Guid EmployeeId, string EmployeeName, string EmployeeCode, int Year, int Month,
    IReadOnlyList<AttendanceDayDto> Days);

public sealed record AttendanceDashboardDayDto(DateOnly Date, int Total, int Present, int Late, int Absent,
    int EarlyDepartures, int Incomplete);
public sealed record AttendanceDepartmentSummaryDto(Guid? DepartmentId, string Department, int Total, int Present);
public sealed record AttendanceDashboardDto(IReadOnlyList<AttendanceDashboardDayDto> Days,
    IReadOnlyList<AttendanceDepartmentSummaryDto> Departments);

public sealed record QuarantineMapRequest(Guid EmployeeId);

public sealed record QuarantineMapResult(bool Mapped, bool AlreadyMapped, Guid EventId, Guid EmployeeId, string Message);

public sealed record QuarantinedEventDto(Guid Id, Guid DeviceId, string EmployeeCode, DateTimeOffset PunchTime,
    string VerificationType, string Direction, DateTimeOffset ReceivedAt, DateTimeOffset? ResolvedAt);
public sealed record RecomputeRequest([Required] DateOnly From, [Required] DateOnly To, Guid? EmployeeId)
{
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (To < From) yield return new ValidationResult("To must be on or after From.", [nameof(To)]);
    }
}
