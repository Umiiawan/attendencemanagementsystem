using AttendanceSystem.Application.Common;
using AttendanceSystem.Application.DTOs.Attendance;

namespace AttendanceSystem.Application.Services;

public interface IAttendanceService
{
    Task<PagedResult<AttendanceDailyDto>> GetDailyAsync(DateOnly date, Guid? departmentId, string? status, Guid? employeeId, int page, int pageSize, CancellationToken cancellationToken);
    Task<AttendanceDashboardDto> GetDashboardAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken);
    Task<AttendanceSummaryDetailDto?> GetSummaryAsync(Guid employeeId, DateOnly date, CancellationToken cancellationToken);
    Task<PagedResult<AttendanceLogDto>> GetLogsAsync(DateOnly? date, Guid? departmentId, string? status, Guid? employeeId, Guid? deviceId, int page, int pageSize, CancellationToken cancellationToken, Guid? logId = null);
    Task<int> RecomputeAsync(DateOnly from, DateOnly to, Guid? employeeId, CancellationToken cancellationToken);
    Task<AttendanceMonthlyDto> GetMonthlyAsync(int year, int month, Guid? departmentId, Guid? employeeId, CancellationToken cancellationToken);
    Task<AttendanceCalendarDto?> GetCalendarAsync(Guid employeeId, int year, int month, CancellationToken cancellationToken);
    Task<PagedResult<QuarantinedEventDto>> GetQuarantinedAsync(int page, int pageSize, CancellationToken cancellationToken);
    Task<int> ReprocessQuarantinedAsync(CancellationToken cancellationToken);
    Task<AttendanceSystem.Application.Common.Result<QuarantineMapResult>> MapQuarantinedAsync(Guid eventId, Guid employeeId, CancellationToken cancellationToken);
}
