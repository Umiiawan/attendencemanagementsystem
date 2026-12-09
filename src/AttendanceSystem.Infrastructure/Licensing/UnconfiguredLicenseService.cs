using AttendanceSystem.Application.Licensing;

namespace AttendanceSystem.Infrastructure.Licensing;

/// <summary>
/// Safe fallback until the signed license validator is implemented.
/// </summary>
public sealed class UnconfiguredLicenseService : ILicenseService
{
    private static readonly LicenseStatus NoLicense = new(
        Status: "NoLicense",
        DaysRemaining: 0,
        IsReadOnly: true,
        Message: "No license is installed.");

    public Task<LicenseStatus> GetStatusAsync(CancellationToken cancellationToken = default)
        => Task.FromResult(NoLicense);
}
