using AttendanceSystem.Application.DTOs.Reports;
namespace AttendanceSystem.Application.Services;
public interface IReportService
{
    Task<ReportTable> GenerateAsync(string type, DateOnly from, DateOnly to, Guid? departmentId, Guid? employeeId, CancellationToken cancellationToken);
    Task<ReportPreviewDto> PreviewAsync(string type, DateOnly from, DateOnly to, Guid? departmentId, Guid? employeeId, int page, int pageSize, CancellationToken cancellationToken);
}
