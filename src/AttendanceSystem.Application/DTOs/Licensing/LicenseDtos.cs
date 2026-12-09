using System.ComponentModel.DataAnnotations;
namespace AttendanceSystem.Application.DTOs.Licensing;
public sealed record LicenseHistoryDto(Guid Id,string Hwid,DateTimeOffset IssuedAt,DateTimeOffset ExpiresAt,string Status,DateTimeOffset ActivatedAt,string? ProductName=null,DateTimeOffset? ValidityStart=null,string? CustomerName=null);
public sealed record LicenseImportResult(bool Imported,string Status,DateTimeOffset ExpiresAt,string Hwid);
public sealed record RenewalRequestDto([Required,StringLength(100,MinimumLength=1)] string CustomerName,[StringLength(2000)] string? Notes);
public sealed record RenewalRequestResult(Guid Id,string Status,DateTimeOffset RequestedAt);
