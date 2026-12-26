using System.ComponentModel.DataAnnotations;

namespace AttendanceSystem.Application.DTOs.Licensing;

public sealed record VendorContactDto(string ProviderName, string? SupportEmail, string? SupportPhone,
    string? WhatsApp, string? Website, string? RenewalInstructions);

public sealed record ActivationInfoDto(string Status, int DaysRemaining, bool IsReadOnly, string? Message,
    string HardwareId, string ProductName, DateTimeOffset? IssuedAt, DateTimeOffset? ValidityStart,
    DateTimeOffset? ExpiresAt, string? CustomerName, int GraceDays, int WarningDays, bool RequiresActivation,
    VendorContactDto Vendor);

public sealed record ActivationRequestInput
{
    [Required, StringLength(100, MinimumLength = 1)] public string CompanyName { get; init; } = string.Empty;
    [EmailAddress, StringLength(254)] public string? Email { get; init; }
    [StringLength(2000)] public string? Notes { get; init; }
}

public sealed record ActivationRequestFile(Guid Id, string Hwid, string ProductName, string? CustomerName,
    string? CustomerEmail, DateTimeOffset RequestedAt, string Version);
public sealed record LicenseAccessStateDto(bool IsRestricted, bool ReportingAvailable, string Message);
