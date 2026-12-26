using AttendanceSystem.Application.DTOs.Scheduling;
using AttendanceSystem.Application.Services;
using AttendanceSystem.Application.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
namespace AttendanceSystem.Api.Controllers;
[ApiController,Authorize,Route("api/v1/holiday-calendars")]
public sealed class HolidayCalendarsController(ISchedulingService service):ControllerBase
{
 [HttpGet, Authorize(Policy = PermissionPolicies.HolidayCalendarsView)] public async Task<IActionResult> List(CancellationToken ct)=>Ok(await service.CalendarsAsync(ct));
 [HttpGet("{id:guid}"), Authorize(Policy = PermissionPolicies.HolidayCalendarsView)] public async Task<IActionResult> Get(Guid id,CancellationToken ct){var x=await service.CalendarAsync(id,ct);return x is null?NotFound():Ok(x);}
 [HttpPost,Authorize(Policy = PermissionPolicies.HolidayCalendarsManage)] public async Task<IActionResult> Create(SaveHolidayCalendarRequest r,CancellationToken ct){var x=await service.SaveCalendarAsync(null,r,ct);return x.IsSuccess?CreatedAtAction(nameof(Get),new{id=x.Value!.Id},x.Value):Error(x.Error,x.ErrorCode);}
 [HttpPut("{id:guid}"),Authorize(Policy = PermissionPolicies.HolidayCalendarsManage)] public async Task<IActionResult> Update(Guid id,SaveHolidayCalendarRequest r,CancellationToken ct){var x=await service.SaveCalendarAsync(id,r,ct);return x.IsSuccess?Ok(x.Value):Error(x.Error,x.ErrorCode);}
 [HttpDelete("{id:guid}"),Authorize(Policy = PermissionPolicies.HolidayCalendarsManage)] public async Task<IActionResult> Delete(Guid id,CancellationToken ct){var x=await service.DeleteCalendarAsync(id,ct);return x.IsSuccess?NoContent():Error(x.Error,x.ErrorCode);}
 [HttpPost("{id:guid}/holidays"),Authorize(Policy = PermissionPolicies.HolidayCalendarsManage)] public async Task<IActionResult> Add(Guid id,SaveHolidayRequest r,CancellationToken ct){var x=await service.AddHolidayAsync(id,r,ct);return x.IsSuccess?StatusCode(201,x.Value):Error(x.Error,x.ErrorCode);}
 [HttpPut("{id:guid}/holidays/{holidayId:guid}"),Authorize(Policy = PermissionPolicies.HolidayCalendarsManage)] public async Task<IActionResult> UpdateHoliday(Guid id,Guid holidayId,SaveHolidayRequest r,CancellationToken ct){var x=await service.UpdateHolidayAsync(id,holidayId,r,ct);return x.IsSuccess?Ok(x.Value):Error(x.Error,x.ErrorCode);}
 [HttpDelete("{id:guid}/holidays/{holidayId:guid}"),Authorize(Policy = PermissionPolicies.HolidayCalendarsManage)] public async Task<IActionResult> DeleteHoliday(Guid id,Guid holidayId,CancellationToken ct){var x=await service.DeleteHolidayAsync(id,holidayId,ct);return x.IsSuccess?NoContent():Error(x.Error,x.ErrorCode);}
 private IActionResult Error(string? message,string? code){var s=code switch{"NOT_FOUND"=>404,"IN_USE" or "DUPLICATE"=>409,_=>400};return StatusCode(s,new ProblemDetails{Status=s,Title=code=="IN_USE"?"Calendar is in use":code=="DUPLICATE"?"Holiday conflict":"Invalid holiday calendar request",Detail=message});}
}
