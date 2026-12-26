using AttendanceSystem.Application.DTOs.Scheduling;
using AttendanceSystem.Application.Services;
using AttendanceSystem.Application.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
namespace AttendanceSystem.Api.Controllers;
[ApiController,Authorize,Route("api/v1/punch-policies")]
public sealed class PunchPoliciesController(ISchedulingService service):ControllerBase
{
 [HttpGet, Authorize(Policy = PermissionPolicies.PunchPoliciesView)] public async Task<IActionResult> List(CancellationToken ct)=>Ok(await service.PoliciesAsync(ct));
 [HttpGet("{id:guid}"), Authorize(Policy = PermissionPolicies.PunchPoliciesView)] public async Task<IActionResult> Get(Guid id,CancellationToken ct){var x=await service.PolicyAsync(id,ct);return x is null?NotFound():Ok(x);}
 [HttpPost,Authorize(Policy = PermissionPolicies.PunchPoliciesManage)] public async Task<IActionResult> Create(SavePunchPolicyRequest r,CancellationToken ct){var x=await service.SavePolicyAsync(null,r,ct);return x.IsSuccess?CreatedAtAction(nameof(Get),new{id=x.Value!.Id},x.Value):Error(x.Error,x.ErrorCode);}
 [HttpPut("{id:guid}"),Authorize(Policy = PermissionPolicies.PunchPoliciesManage)] public async Task<IActionResult> Update(Guid id,SavePunchPolicyRequest r,CancellationToken ct){var x=await service.SavePolicyAsync(id,r,ct);return x.IsSuccess?Ok(x.Value):Error(x.Error,x.ErrorCode);}
 [HttpDelete("{id:guid}"),Authorize(Policy = PermissionPolicies.PunchPoliciesManage)] public async Task<IActionResult> Delete(Guid id,CancellationToken ct){var x=await service.DeletePolicyAsync(id,ct);return x.IsSuccess?NoContent():Error(x.Error,x.ErrorCode);}
 [HttpPost("{id:guid}/set-default"),Authorize(Policy = PermissionPolicies.PunchPoliciesManage)] public async Task<IActionResult> SetDefault(Guid id,CancellationToken ct){var x=await service.SetDefaultAsync(id,ct);return x.IsSuccess?Ok(x.Value):Error(x.Error,x.ErrorCode);}
 private IActionResult Error(string? message,string? code){var s=code switch{"NOT_FOUND"=>404,"IN_USE" or "DEFAULT_POLICY"=>409,_=>400};return StatusCode(s,new ProblemDetails{Status=s,Title=code is "IN_USE" or "DEFAULT_POLICY"?"Punch policy is in use":"Invalid punch policy request",Detail=message});}
}
