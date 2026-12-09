using AttendanceSystem.Application.DTOs.Licensing;
using Microsoft.Extensions.Configuration;

namespace AttendanceSystem.Infrastructure.Licensing;

/// <summary>Configurable provider contact details shown on activation and renewal screens. Never invented.</summary>
public static class VendorContactResolver
{
    public static VendorContactDto Resolve(IConfiguration config) => new(
        string.IsNullOrWhiteSpace(config["Vendor:ProviderName"]) ? "Attendance System" : config["Vendor:ProviderName"]!.Trim(),
        NullIfBlank(config["Vendor:SupportEmail"]),
        NullIfBlank(config["Vendor:SupportPhone"]),
        NullIfBlank(config["Vendor:WhatsApp"]),
        NullIfBlank(config["Vendor:Website"]),
        string.IsNullOrWhiteSpace(config["Vendor:RenewalInstructions"])
            ? "Contact your software provider to obtain the owner activation credential."
            : config["Vendor:RenewalInstructions"]!.Trim());

    private static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
