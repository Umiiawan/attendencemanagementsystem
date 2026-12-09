namespace AttendanceSystem.Application.DTOs.Doors;

public sealed record DoorDto(
    Guid Id,
    string Name,
    string LockType,
    string Status,
    IReadOnlyList<Guid> DeviceIds);
