using AttendanceSystem.Application.Common;
using AttendanceSystem.Application.DTOs.Doors;

namespace AttendanceSystem.Application.Services;

public interface IDoorService
{
    Task<IReadOnlyList<DoorDto>> ListAsync(CancellationToken cancellationToken);
    Task<DoorDto?> GetAsync(Guid id, CancellationToken cancellationToken);
    Task<Result<DoorDto>> CreateAsync(CreateDoorRequest request, CancellationToken cancellationToken);
    Task<Result<DoorDto>> UpdateAsync(Guid id, UpdateDoorRequest request, CancellationToken cancellationToken);
    Task<Result> DeleteAsync(Guid id, CancellationToken cancellationToken);
    Task<Result<DoorDeviceDto>> LinkDeviceAsync(
        Guid doorId,
        LinkDeviceRequest request,
        CancellationToken cancellationToken);
    Task<Result> UnlinkDeviceAsync(
        Guid doorId,
        Guid deviceId,
        CancellationToken cancellationToken);
    Task<Result<DoorStatusDto>> GetStatusAsync(Guid doorId, CancellationToken cancellationToken);
    Task<Result<DoorOperationResult>> UnlockAsync(Guid doorId, CancellationToken cancellationToken);
    Task<Result<DoorOperationResult>> UnlockAsync(Guid doorId, string reason, CancellationToken cancellationToken);
    Task<Result<DoorOperationResult>> LockAsync(Guid doorId, CancellationToken cancellationToken);
    Task<Result<DoorOperationResult>> LockAsync(Guid doorId, string reason, CancellationToken cancellationToken);
    Task<DoorUnlockAllResult> UnlockAllAsync(CancellationToken cancellationToken);
    Task<DoorUnlockAllResult> UnlockAllAsync(string? reason, CancellationToken cancellationToken);
}
