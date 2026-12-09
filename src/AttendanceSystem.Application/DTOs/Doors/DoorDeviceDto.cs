namespace AttendanceSystem.Application.DTOs.Doors;

public sealed record DoorDeviceDto(Guid DoorId, Guid DeviceId, string Direction);
