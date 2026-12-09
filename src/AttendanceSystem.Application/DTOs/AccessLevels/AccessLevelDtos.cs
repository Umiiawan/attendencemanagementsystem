using System.ComponentModel.DataAnnotations;
namespace AttendanceSystem.Application.DTOs.AccessLevels;
public sealed record AccessLevelDto(Guid Id, string Name, Guid? TimeZoneId, IReadOnlyList<Guid> DoorIds);
public sealed record SaveAccessLevelRequest([Required, StringLength(100, MinimumLength = 1)] string Name, Guid? TimeZoneId = null);
public sealed record AccessLevelDoorRequest([Required] Guid DoorId);
public sealed record ApplyAccessLevelRequest([Required, MinLength(1)] IReadOnlyList<Guid> EmployeeIds);
