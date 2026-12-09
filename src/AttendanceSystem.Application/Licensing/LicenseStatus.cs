namespace AttendanceSystem.Application.Licensing;

public sealed record LicenseStatus(
    string Status,
    int DaysRemaining,
    bool IsReadOnly,
    string? Message,
    DateTimeOffset? IssuedAt = null,
    DateTimeOffset? ValidityStart = null,
    DateTimeOffset? ExpiresAt = null,
    string? CustomerName = null,
    string? ProductName = null,
    int GraceDays = 0,
    int WarningDays = 15,
    bool HasSubscription = false)
{
    /// <summary>A locally issued license or owner subscription has not been activated for this machine yet.</summary>
    public bool RequiresActivation => string.Equals(Status, "NoLicense", StringComparison.OrdinalIgnoreCase);
    public bool IsWarning => string.Equals(Status, "Active", StringComparison.OrdinalIgnoreCase) && DaysRemaining <= WarningDays;
    public bool IsExpired => string.Equals(Status, "Expired", StringComparison.OrdinalIgnoreCase)
        || string.Equals(Status, "ClockRollback", StringComparison.OrdinalIgnoreCase);
    public bool InGrace => string.Equals(Status, "Grace", StringComparison.OrdinalIgnoreCase);
    public bool IsActive => string.Equals(Status, "Active", StringComparison.OrdinalIgnoreCase);
    public DateTimeOffset? GraceEndsAt => ExpiresAt?.AddDays(GraceDays);
}

public sealed record LicenseVendorContact(string ProviderName, string? SupportEmail, string? SupportPhone,
    string? WhatsApp, string? Website, string? RenewalInstructions);
