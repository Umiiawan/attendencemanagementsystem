using AttendanceSystem.Application.Common;
using AttendanceSystem.Application.DTOs.Devices;

namespace AttendanceSystem.Application.Services;

public interface IDeviceService
{
    Task<PagedResult<DeviceDto>> ListAsync(int page, int pageSize, string? brand, string? status, string? search, CancellationToken cancellationToken);
    Task<DeviceDto?> GetAsync(Guid id, CancellationToken cancellationToken);
    Task<Result<DeviceDto>> CreateAsync(CreateDeviceRequest request, CancellationToken cancellationToken);
    Task<Result<DeviceDto>> UpdateAsync(Guid id, UpdateDeviceRequest request, CancellationToken cancellationToken);
    Task<Result> DeleteAsync(Guid id, CancellationToken cancellationToken);

    Task<Result<DeviceConnectionResult>> ConnectAsync(Guid id, CancellationToken cancellationToken);
    Task<Result<DeviceConnectionResult>> ReconnectAsync(Guid id, CancellationToken cancellationToken);
    Task<Result<DeviceConnectionResult>> TestConnectionAsync(Guid id, CancellationToken cancellationToken);
    Task<Result<DeviceDiagnosticsDto>> DiagnosticsAsync(Guid id, CancellationToken cancellationToken);
    Task<Result<DeviceCredentialsDto>> UpdateCredentialsAsync(Guid id, DeviceCredentialsRequest request, CancellationToken cancellationToken);
    Task<Result<DeviceDto>> SetScheduleAsync(Guid id, bool enabled, int interval, CancellationToken cancellationToken);
    Task<Result<DeviceDto>> SetEnabledAsync(Guid id, bool enabled, CancellationToken cancellationToken);
    Task<Result<DeviceSyncResultDto>> SyncNowAsync(Guid id, CancellationToken cancellationToken);
    Task<DeviceSyncStatusDto?> SyncStatusAsync(Guid id, CancellationToken cancellationToken);

    // Legacy operation surface kept for backward compatibility.
    Task<Result<DeviceOperationResult>> SyncAsync(Guid id, CancellationToken cancellationToken);
    Task<Result<DeviceOperationResult>> UnlockAsync(Guid id, UnlockDeviceRequest request, CancellationToken cancellationToken);
}
