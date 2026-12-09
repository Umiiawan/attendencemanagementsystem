namespace AttendanceSystem.VendorTool;

public sealed record CustomerInfo(string Name, string Email);

public sealed record LicenseFeatures(int MaxDevices, int MaxDoors, int MaxEmployees, bool AccessControl,
    bool AdvancedReports, string LicenseTier);

/// <summary>Signed payload. ProductName/ValidityStart are optional only for backwards compatibility with
/// licenses issued before Sprint E; every newly generated license includes them.</summary>
public sealed record LicensePayload(Guid LicenseId, string Hwid, CustomerInfo Customer, DateTime IssuedAt,
    DateTime ExpiresAt, int GraceDays, LicenseFeatures Features, string ProductName = "Attendance System",
    DateTime? ValidityStart = null);

public sealed record LicenseFile(string Format, string Payload, string Signature, string KeyId);
