using System.ComponentModel.DataAnnotations;

namespace AttendanceSystem.Application.DTOs.Doors;

/// <summary>Sensitive physical operation. Both a human reason and an explicit confirmation are required.</summary>
public sealed record DoorOperationRequest
{
    [Required, StringLength(200, MinimumLength = 3)] public string Reason { get; init; } = string.Empty;
    /// <summary>Must be true. Guards against accidental double submissions and scripts.</summary>
    public bool Confirm { get; init; }
    [Range(1, 300)] public int Seconds { get; init; } = 5;
    [StringLength(100)] public string? RequestToken { get; init; }
}
