using AttendanceSystem.Application.Common;
using AttendanceSystem.Application.DTOs.AccessLevels;
namespace AttendanceSystem.Application.Services;
public interface IAccessLevelService
{
 Task<IReadOnlyList<AccessLevelDto>> ListAsync(CancellationToken cancellationToken);
 Task<AccessLevelDto?> GetAsync(Guid id, CancellationToken cancellationToken);
 Task<Result<AccessLevelDto>> CreateAsync(SaveAccessLevelRequest request, CancellationToken cancellationToken);
 Task<Result<AccessLevelDto>> UpdateAsync(Guid id, SaveAccessLevelRequest request, CancellationToken cancellationToken);
 Task<Result> DeleteAsync(Guid id, CancellationToken cancellationToken);
 Task<Result<AccessLevelDto>> AddDoorAsync(Guid id, Guid doorId, CancellationToken cancellationToken);
 Task<Result> RemoveDoorAsync(Guid id, Guid doorId, CancellationToken cancellationToken);
 Task<Result<int>> ApplyAsync(Guid id, ApplyAccessLevelRequest request, CancellationToken cancellationToken);
}
