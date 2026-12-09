using System.ComponentModel.DataAnnotations;
using AttendanceSystem.Application.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
namespace AttendanceSystem.Api.Controllers;
[ApiController,Authorize(Policy="AdminOnly"),Route("api/v1/audit-logs")]
public sealed class AuditController(IEventQueryService service):ControllerBase
{
 [HttpGet] public async Task<IActionResult> List([FromQuery]Guid? userId,[FromQuery,StringLength(100)]string? action,[FromQuery]DateTimeOffset? from,[FromQuery]DateTimeOffset? to,[FromQuery,Range(1,int.MaxValue)]int page=1,[FromQuery,Range(1,100)]int pageSize=25,CancellationToken ct=default){if(from>to)return BadRequest(new ProblemDetails{Status=400,Title="Invalid date range"});return Ok(await service.AuditAsync(userId,action,from,to,page,pageSize,ct));}
}
