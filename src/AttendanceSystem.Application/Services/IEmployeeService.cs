using AttendanceSystem.Application.Common;
using AttendanceSystem.Application.DTOs.Employees;

namespace AttendanceSystem.Application.Services;

public interface IEmployeeService
{
    Task<PagedResult<EmployeeDto>> ListAsync(
        int page,
        int pageSize,
        Guid? departmentId,
        string? status,
        Guid? accessLevelId,
        string? search,
        CancellationToken cancellationToken, string sort = "name");

    Task<EmployeeDto?> GetAsync(Guid id, CancellationToken cancellationToken);
    Task<Result<EmployeeDto>> CreateAsync(CreateEmployeeRequest request, CancellationToken cancellationToken);
    Task<Result<EmployeeDto>> UpdateAsync(Guid id, UpdateEmployeeRequest request, CancellationToken cancellationToken);
    Task<Result> DeleteAsync(Guid id, CancellationToken cancellationToken);
    Task<Result<EmployeeCredentialDto>> AddCredentialAsync(
        Guid employeeId,
        AddEmployeeCredentialRequest request,
        CancellationToken cancellationToken);
    Task<IReadOnlyList<EmployeeCredentialDto>> ListCredentialsAsync(Guid employeeId, CancellationToken cancellationToken);
    Task<Result> RemoveCredentialAsync(
        Guid employeeId,
        Guid credentialId,
        CancellationToken cancellationToken);
    Task<Result<CredentialEnrollmentResult>> EnrollCredentialAsync(
        Guid employeeId,
        Guid credentialId,
        CancellationToken cancellationToken);
    Task<Result<EmployeeDto>> AssignAccessLevelAsync(
        Guid employeeId,
        AssignAccessLevelRequest request,
        CancellationToken cancellationToken);
    Task<IReadOnlyList<EmployeeOverrideDto>> ListOverridesAsync(Guid employeeId, CancellationToken cancellationToken);
    Task<Result<Guid>> AddOverrideAsync(
        Guid employeeId,
        CreateEmployeeOverrideRequest request,
        CancellationToken cancellationToken);
    Task<Result> RemoveOverrideAsync(
        Guid employeeId,
        Guid overrideId,
        CancellationToken cancellationToken);
    Task<Result<EmployeeSyncResult>> SyncAsync(Guid employeeId, CancellationToken cancellationToken);

    // Photo management
    Task<Result<EmployeePhotoDto>> UploadPhotoAsync(Guid id, Stream stream, string contentType, CancellationToken cancellationToken);
    Task<Result<Stream>> GetPhotoAsync(Guid id, CancellationToken cancellationToken);
    Task<Result> DeletePhotoAsync(Guid id, CancellationToken cancellationToken);
    Task<Result<EmployeeDto>> RemovePhotoAsync(Guid id, CancellationToken cancellationToken);
}
