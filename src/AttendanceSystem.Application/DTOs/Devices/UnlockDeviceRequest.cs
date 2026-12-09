using System.ComponentModel.DataAnnotations;

namespace AttendanceSystem.Application.DTOs.Devices;

public sealed record UnlockDeviceRequest
{
    [Range(0, 255)]
    public int DoorIndex { get; init; }

    [Range(1, 300)]
    public int Seconds { get; init; }
}
