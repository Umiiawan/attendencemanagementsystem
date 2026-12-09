using System.ComponentModel.DataAnnotations;

namespace AttendanceSystem.Application.DTOs.Employees;

public sealed record AddEmployeeCredentialRequest
{
    public Guid DeviceId { get; init; }

    [Required, RegularExpression("^(?i:face|fingerprint|card|pin)$")]
    public string CredentialType { get; init; } = string.Empty;
}
