using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using AttendanceSystem.Application.Services;
using AttendanceSystem.Application.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AttendanceSystem.Api.Controllers;

using System.ComponentModel.DataAnnotations;

public sealed record AlarmResolutionRequest([property: Required, System.ComponentModel.DataAnnotations.StringLength(1000, MinimumLength=3)] string Notes);
[ApiController,Authorize,Route("api/v1/door-events")]
public sealed class DoorEventsController(IEventQueryService service):ControllerBase
{
 [HttpGet, Authorize(Policy = PermissionPolicies.DoorEventsRead)] public async Task<IActionResult> List([FromQuery]Guid? doorId,[FromQuery]Guid? employeeId,[FromQuery,StringLength(20)]string? result,[FromQuery]DateTimeOffset? from,[FromQuery]DateTimeOffset? to,[FromQuery,Range(1,int.MaxValue)]int page=1,[FromQuery,Range(1,100)]int pageSize=25,CancellationToken ct=default){if(from>to)return BadRequest(new ProblemDetails{Status=400,Title="Invalid date range"});return Ok(await service.DoorEventsAsync(doorId,employeeId,result,from,to,page,pageSize,ct));}
 [HttpGet("alarms"), Authorize(Policy = PermissionPolicies.DoorEventsRead)] public async Task<IActionResult> Alarms([FromQuery]bool acknowledged=false,[FromQuery,Range(1,int.MaxValue)]int page=1,[FromQuery,Range(1,100)]int pageSize=25,CancellationToken ct=default)=>Ok(await service.AlarmsAsync(acknowledged,page,pageSize,ct));
 [HttpPost("alarms/{id:guid}/ack"),Authorize(Policy = "AdminOnly")] public async Task<IActionResult> Acknowledge(Guid id,CancellationToken ct){Guid? userId=Guid.TryParse(User.FindFirstValue("sub"),out var uid)?uid:null;return await service.AcknowledgeAlarmAsync(id,userId,ct)?NoContent():NotFound();}
 [HttpPost("alarms/{id:guid}/resolve"),Authorize(Policy="AdminOnly")] public async Task<IActionResult> Resolve(Guid id,[FromBody] AlarmResolutionRequest request,CancellationToken ct){Guid? userId=Guid.TryParse(User.FindFirstValue("sub"),out var uid)?uid:null;return await service.ResolveAlarmAsync(id,userId,request.Notes,ct)?NoContent():NotFound();}
}
