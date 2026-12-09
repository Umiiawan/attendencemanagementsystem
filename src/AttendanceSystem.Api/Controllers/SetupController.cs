using AttendanceSystem.Infrastructure.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.ComponentModel.DataAnnotations;

namespace AttendanceSystem.Api.Controllers;

[ApiController]
[Authorize(Policy = "AdminOnly")]
[Route("api/v1/setup")]
public sealed class SetupController(SetupStateService setup) : ControllerBase
{
    [HttpGet("state")]
    public async Task<IActionResult> State(CancellationToken cancellationToken) => Ok(await setup.GetAsync(cancellationToken));

    [HttpPost("progress")]
    public async Task<IActionResult> Progress([FromBody] ProgressRequest request, CancellationToken cancellationToken)
        => Ok(await setup.SaveProgressAsync(new SetupProgressRequest(request.Step, request.Completed), cancellationToken));

    public sealed record ProgressRequest([Required, StringLength(50, MinimumLength = 1)] string Step, bool Completed);
}
