using AttendanceSystem.Application.DTOs.Licensing;
using AttendanceSystem.Application.Licensing;
namespace AttendanceSystem.Application.Services;
public sealed record RenewalRequestFile(Guid Id,string Hwid,string CustomerName,string? Notes,DateTimeOffset RequestedAt,string Status,string Version,string? CustomerEmail=null,string? ProductName=null,DateTimeOffset? CurrentExpiresAt=null);

public sealed class LicenseConfigurationException(string message):Exception(message);
public interface ILicenseManagementService
{
 Task<string> GetHardwareIdAsync(CancellationToken ct);
 Task<IReadOnlyList<LicenseHistoryDto>> GetHistoryAsync(CancellationToken ct);
 Task<LicenseImportResult> ImportAsync(Stream stream,CancellationToken ct);
 Task<RenewalRequestResult> RequestRenewalAsync(string customerName,string? notes,CancellationToken ct);
 Task<RenewalRequestFile> GetRenewalRequestAsync(Guid id,CancellationToken ct);
}
