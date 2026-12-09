using System.ComponentModel.DataAnnotations;
namespace AttendanceSystem.Application.DTOs.Scheduling;
public sealed record TimeZoneDto(Guid Id,string Name,Guid? HolidayCalendarId,bool Is24_7,IReadOnlyList<ScheduleDto> Schedules);
public sealed record ScheduleDto(Guid Id,short DayOfWeek,TimeOnly StartTime,TimeOnly EndTime,bool IsOvernight);
public sealed record SaveTimeZoneRequest([Required,StringLength(100,MinimumLength=1)] string Name,Guid? HolidayCalendarId,bool Is24_7);
public sealed record SaveScheduleRequest([Range(0,6)] short DayOfWeek,TimeOnly StartTime,TimeOnly EndTime) : IValidatableObject
{ public IEnumerable<ValidationResult> Validate(ValidationContext c) { if(StartTime==EndTime) yield return new("Schedule start and end times cannot be equal.",[nameof(EndTime)]); } }
