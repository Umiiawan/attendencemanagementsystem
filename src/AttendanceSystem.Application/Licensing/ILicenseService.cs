namespace AttendanceSystem.Application.Licensing;

public interface ILicenseService
{
    Task<LicenseStatus> GetStatusAsync(CancellationToken cancellationToken = default);
}
