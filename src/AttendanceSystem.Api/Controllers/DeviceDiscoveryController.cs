using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using AttendanceSystem.Application.DeviceDiscovery;
using AttendanceSystem.Application.Common.Network;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AttendanceSystem.Api.Controllers;

[ApiController]
[Route("api/devices/discovery")]
[Authorize(Roles = "Administrator")]
public class DeviceDiscoveryController : ControllerBase
{
    private readonly IDiscoveryCoordinator _coordinator;
    private readonly INetworkInterfaceMonitor _interfaceMonitor;

    public DeviceDiscoveryController(
        IDiscoveryCoordinator coordinator,
        INetworkInterfaceMonitor interfaceMonitor)
    {
        _coordinator = coordinator;
        _interfaceMonitor = interfaceMonitor;
    }

    [HttpGet("interfaces")]
    public IActionResult GetNetworkInterfaces()
    {
        var interfaces = _interfaceMonitor.GetActiveInterfaces();
        return Ok(interfaces);
    }

    [HttpPost("scan")]
    public async Task<IActionResult> StartScan([FromBody] StartScanRequest request, CancellationToken cancellationToken)
    {
        var interfaces = request.InterfaceIds?.Select(id => _interfaceMonitor.GetActiveInterfaces()
            .FirstOrDefault(ni => ni.Id == id)).Where(ni => ni != null).ToList() ?? _interfaceMonitor.GetActiveInterfaces().ToList();

        var result = await _coordinator.StartScanAsync(interfaces, cancellationToken);
        return result.Success ? Ok(result) : BadRequest(result.Message);
    }

    [HttpPost("cancel")]
    public IActionResult CancelScan()
    {
        _coordinator.CancelScanAsync();
        return Ok();
    }

    [HttpGet("status")]
    public IActionResult GetScanStatus()
    {
        var status = _coordinator.GetScanStatus();
        return Ok(status);
    }

    [HttpGet("results")]
    public IActionResult GetScanResults()
    {
        var results = _coordinator.GetScanResults();
        return Ok(results);
    }
}

public record StartScanRequest(List<string>? InterfaceIds);
