namespace AttendanceSystem.Application.DTOs.Doors;

public sealed record DoorStatusDto(
    Guid DoorId,
    string Status,
    IReadOnlyList<DoorDeviceStatusDto> Devices);

public sealed record DoorDeviceStatusDto(Guid DeviceId, bool Connected, string Message);
