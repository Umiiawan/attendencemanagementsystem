using System.ComponentModel.DataAnnotations;
namespace AttendanceSystem.Application.DTOs.Scheduling;
public sealed record HolidayCalendarDto(Guid Id,string Name,IReadOnlyList<HolidayDto> Holidays);
public sealed record HolidayDto(Guid Id,DateOnly Date,string Name);
public sealed record SaveHolidayCalendarRequest([Required,StringLength(100,MinimumLength=1)] string Name);
public sealed record SaveHolidayRequest(DateOnly Date,[Required,StringLength(100,MinimumLength=1)] string Name);
public sealed record PunchPolicyDto(Guid Id,string Name,string Type,int DuplicateWindowSec,int? MaxPunchesPerDay,string IncompleteHandling,int BreakDeductionMin,bool IsDefault);
public sealed record SavePunchPolicyRequest([Required,StringLength(100,MinimumLength=1)] string Name,[Required] string Type,[Range(0,3600)] int DuplicateWindowSec,int? MaxPunchesPerDay,[Required] string IncompleteHandling,[Range(0,1440)] int BreakDeductionMin) : IValidatableObject
{ public IEnumerable<ValidationResult> Validate(ValidationContext c) { if(Type is not ("two_punch" or "four_punch" or "infinite")) yield return new("Type must be two_punch, four_punch, or infinite.",[nameof(Type)]); if(IncompleteHandling is not ("mark_incomplete" or "use_shift_end" or "treat_absent")) yield return new("IncompleteHandling is invalid.",[nameof(IncompleteHandling)]); if(MaxPunchesPerDay is <= 0 or > 1000) yield return new("MaxPunchesPerDay must be between 1 and 1000 when provided.",[nameof(MaxPunchesPerDay)]); if(Type=="four_punch" && MaxPunchesPerDay is < 4) yield return new("Four punch policies must allow at least four punches per day.",[nameof(MaxPunchesPerDay)]); } }
