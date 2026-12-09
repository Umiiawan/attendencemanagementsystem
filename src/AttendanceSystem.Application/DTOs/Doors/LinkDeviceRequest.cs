using System.ComponentModel.DataAnnotations;

namespace AttendanceSystem.Application.DTOs.Doors;

public sealed record LinkDeviceRequest
{
    public Guid DeviceId { get; init; }

    [Required, RegularExpression("^(?i:in|out|both)$")]
    public string Direction { get; init; } = "both";
}
