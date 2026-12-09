using AttendanceSystem.Application.Common;
using AttendanceSystem.Application.DTOs.MasterData;

namespace AttendanceSystem.Application.Services;

public interface IDepartmentService
{
    Task<PagedResult<DepartmentDto>> ListAsync(int page, int pageSize, string? search, bool? active, CancellationToken cancellationToken);
    Task<DepartmentDto?> GetAsync(Guid id, CancellationToken cancellationToken);
    Task<Result<DepartmentDto>> CreateAsync(SaveDepartmentRequest request, CancellationToken cancellationToken);
    Task<Result<DepartmentDto>> UpdateAsync(Guid id, SaveDepartmentRequest request, CancellationToken cancellationToken);
    Task<Result<DepartmentDto>> SetActiveAsync(Guid id, bool active, CancellationToken cancellationToken);
    Task<Result> DeleteAsync(Guid id, CancellationToken cancellationToken);
}

public interface IShiftService
{
    Task<IReadOnlyList<ShiftDto>> ListAsync(bool? active, CancellationToken cancellationToken);
    Task<ShiftDto?> GetAsync(Guid id, CancellationToken cancellationToken);
    Task<Result<ShiftDto>> CreateAsync(SaveShiftRequest request, CancellationToken cancellationToken);
    Task<Result<ShiftDto>> UpdateAsync(Guid id, SaveShiftRequest request, CancellationToken cancellationToken);
    Task<Result> DeleteAsync(Guid id, CancellationToken cancellationToken);
}

public interface IUserService
{
    Task<PagedResult<UserDto>> ListAsync(int page, int pageSize, string? search, CancellationToken cancellationToken);
    Task<UserDto?> GetAsync(Guid id, CancellationToken cancellationToken);
    Task<Result<UserDto>> CreateAsync(CreateUserRequest request, CancellationToken cancellationToken);
    Task<Result<UserDto>> UpdateAsync(Guid id, UpdateUserRequest request, CancellationToken cancellationToken);
    Task<Result> ResetPasswordAsync(Guid id, ResetPasswordRequest request, CancellationToken cancellationToken);
}
