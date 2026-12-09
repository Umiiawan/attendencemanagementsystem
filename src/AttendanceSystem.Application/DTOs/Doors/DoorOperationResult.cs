namespace AttendanceSystem.Application.DTOs.Doors;

public sealed record DoorOperationResult(
    Guid DoorId,
    bool Succeeded,
    string Status,
    string Message,
    IReadOnlyList<DoorDeviceOperationDto> Devices,
    bool IsSupported = true);

public sealed record DoorDeviceOperationDto(Guid DeviceId, bool Succeeded, string Message);

public sealed record DoorUnlockAllResult(
    IReadOnlyList<DoorOperationResult> Doors,
    int Succeeded,
    int Failed);
