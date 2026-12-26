using AttendanceSystem.Application.DTOs.Scheduling;
using AttendanceSystem.Application.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AttendanceSystem.Api.Controllers;
[ApiController,Authorize(Policy = "AdminOnly"),Route("api/v1/time-zones")]
public sealed class TimeZonesController(ISchedulingService service):ControllerBase
{
 [HttpGet] public async Task<IActionResult> List(CancellationToken ct)=>Ok(await service.TimeZonesAsync(ct));
 [HttpGet("{id:guid}")] public async Task<IActionResult> Get(Guid id,CancellationToken ct){var x=await service.TimeZoneAsync(id,ct);return x is null?NotFound():Ok(x);}
 [HttpPost,Authorize(Policy="AdminOnly")] public async Task<IActionResult> Create(SaveTimeZoneRequest r,CancellationToken ct){var x=await service.SaveTimeZoneAsync(null,r,ct);return x.IsSuccess?CreatedAtAction(nameof(Get),new{id=x.Value!.Id},x.Value):Error(x.Error,x.ErrorCode);}
 [HttpPut("{id:guid}"),Authorize(Policy="AdminOnly")] public async Task<IActionResult> Update(Guid id,SaveTimeZoneRequest r,CancellationToken ct){var x=await service.SaveTimeZoneAsync(id,r,ct);return x.IsSuccess?Ok(x.Value):Error(x.Error,x.ErrorCode);}
 [HttpDelete("{id:guid}"),Authorize(Policy="AdminOnly")] public async Task<IActionResult> Delete(Guid id,CancellationToken ct){var x=await service.DeleteTimeZoneAsync(id,ct);return x.IsSuccess?NoContent():Error(x.Error,x.ErrorCode);}
 [HttpPost("{id:guid}/schedules"),Authorize(Policy="AdminOnly")] public async Task<IActionResult> AddSchedule(Guid id,SaveScheduleRequest r,CancellationToken ct){var x=await service.AddScheduleAsync(id,r,ct);return x.IsSuccess?StatusCode(201,x.Value):Error(x.Error,x.ErrorCode);}
 [HttpPut("{id:guid}/schedules/{scheduleId:guid}"),Authorize(Policy="AdminOnly")] public async Task<IActionResult> UpdateSchedule(Guid id,Guid scheduleId,SaveScheduleRequest r,CancellationToken ct){var x=await service.UpdateScheduleAsync(id,scheduleId,r,ct);return x.IsSuccess?Ok(x.Value):Error(x.Error,x.ErrorCode);}
 [HttpDelete("{id:guid}/schedules/{scheduleId:guid}"),Authorize(Policy="AdminOnly")] public async Task<IActionResult> DeleteSchedule(Guid id,Guid scheduleId,CancellationToken ct){var x=await service.DeleteScheduleAsync(id,scheduleId,ct);return x.IsSuccess?NoContent():Error(x.Error,x.ErrorCode);}
 private IActionResult Error(string? message,string? code){var s=code switch{"NOT_FOUND" or "NOT_FOUND_CALENDAR"=>404,"IN_USE"=>409,_=>400};return StatusCode(s,new ProblemDetails{Status=s,Title=code=="IN_USE"?"Time zone is in use":"Invalid time zone request",Detail=message});}
}
