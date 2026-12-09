using System.ComponentModel.DataAnnotations;

namespace AttendanceSystem.Application.DTOs.Employees;

public sealed record EmployeeOverrideDto(Guid Id, Guid EmployeeId, Guid DoorId, string? DoorName, bool Allowed,
    DateTimeOffset? ValidFrom, DateTimeOffset? ValidTo, string? Reason, bool IsActive);

public sealed record CreateEmployeeOverrideRequest : IValidatableObject
{
    public Guid DoorId { get; init; }
    public bool Allowed { get; init; }
    public DateTimeOffset? ValidFrom { get; init; }
    public DateTimeOffset? ValidTo { get; init; }

    [StringLength(500)]
    public string? Reason { get; init; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (ValidFrom.HasValue && ValidTo.HasValue && ValidTo <= ValidFrom)
        {
            yield return new ValidationResult(
                "ValidTo must be later than ValidFrom.",
                [nameof(ValidTo)]);
        }
    }
}
