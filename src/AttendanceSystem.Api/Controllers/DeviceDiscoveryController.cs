using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using AttendanceSystem.Application.DeviceDiscovery;
using AttendanceSystem.Application.Common.Network;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AttendanceSystem.Api.Controllers;

[ApiController]
[Route("api/v1/devices/discovery")]
[Authorize(Policy = "AdminOnly")]
public class DeviceDiscoveryController : ControllerBase
{
    private readonly IDiscoveryCoordinator _coordinator;
    private readonly INetworkInterfaceMonitor _interfaceMonitor;
    private readonly IDiscoverySettingsService _settings;
    private readonly IKnownDeviceAddressProvider _knownDevices;

    public DeviceDiscoveryController(
        IDiscoveryCoordinator coordinator,
        INetworkInterfaceMonitor interfaceMonitor,
        IDiscoverySettingsService settings,
        IKnownDeviceAddressProvider knownDevices)
    {
        _coordinator = coordinator;
        _interfaceMonitor = interfaceMonitor;
        _settings = settings;
        _knownDevices = knownDevices;
    }

    [HttpGet("settings")]
    public async Task<IActionResult> GetSettings(CancellationToken cancellationToken)
        => Ok(await _settings.GetAsync(cancellationToken));

    [HttpPut("settings")]
    public async Task<IActionResult> SaveSettings([FromBody] SaveDiscoverySettingsRequest request, CancellationToken cancellationToken)
    {
        try
        {
            return Ok(await _settings.SaveAsync(request, cancellationToken));
        }
        catch (ArgumentException exception)
        {
            return BadRequest(new ProblemDetails { Status = 400, Title = "Invalid discovery settings", Detail = exception.Message });
        }
    }

    [HttpGet("interfaces")]
    public IActionResult GetNetworkInterfaces()
    {
        var interfaces = _interfaceMonitor.GetActiveInterfaces().Select(ToView);
        return Ok(interfaces);
    }

    [HttpPost("scan")]
    public async Task<IActionResult> StartScan([FromBody] StartScanRequest request, CancellationToken cancellationToken)
    {
        var interfaces = request.InterfaceIds?.Select(id => _interfaceMonitor.GetActiveInterfaces()
            .FirstOrDefault(ni => ni.Id == id)).Where(ni => ni != null).Select(ni => ni!).ToList() ?? _interfaceMonitor.GetActiveInterfaces().ToList();

        var knownAddresses = await _knownDevices.GetKnownAddressesAsync(cancellationToken);
        var result = await _coordinator.StartScanAsync(interfaces, cancellationToken, knownAddresses);
        return result.Success ? Ok(result) : BadRequest(result.Message);
    }

    [HttpPost("cancel")]
    public async Task<IActionResult> CancelScan(CancellationToken cancellationToken)
    {
        await _coordinator.CancelScanAsync();
        return Ok();
    }

    [HttpGet("status")]
    public IActionResult GetScanStatus()
    {
        var status = _coordinator.GetScanStatus();
        return Ok(new
        {
            State = status.State.ToString(),
            status.Progress,
            status.StartedAt,
            status.CompletedAt
        });
    }

    [HttpGet("results")]
    public IActionResult GetScanResults()
    {
        var results = _coordinator.GetScanResults().Select(candidate => new NetworkCandidateView(
            candidate.Address.ToString(), candidate.Port, candidate.Protocol, ToView(candidate.Interface),
            candidate.Timestamp, candidate.Type.ToString(), candidate.UnverifiedManufacturer,
            candidate.MacAddress, candidate.ObservedOpenPorts, candidate.EvidenceSources, candidate.ProtocolHints,
            candidate.Reachability.ToString(), candidate.SuggestedAction, candidate.Subnet,
            candidate.FirstObservedAt, candidate.LastObservedAt));
        return Ok(results);
    }

    private static NetworkInterfaceView ToView(NetworkInterfaceInfo ni) => new(
        ni.Id, ni.Name, ni.Description, ni.Status.ToString(), ni.IsEthernet, ni.IsWifi, ni.IsActive,
        ni.IPv4Addresses.Select(a => a.ToString()).ToList(),
        ni.IPv4SubnetMasks, ni.IPv4PrefixLengths,
        ni.Gateways.Select(g => g.ToString()).ToList());
}

public record StartScanRequest(List<string>? InterfaceIds);

public sealed record NetworkInterfaceView(string Id, string Name, string Description, string Status, bool IsEthernet,
    bool IsWifi, bool IsActive,
    [property: System.Text.Json.Serialization.JsonPropertyName("ipv4Addresses")] IReadOnlyList<string> IPv4Addresses,
    [property: System.Text.Json.Serialization.JsonPropertyName("ipv4SubnetMasks")] IReadOnlyList<string> IPv4SubnetMasks,
    [property: System.Text.Json.Serialization.JsonPropertyName("ipv4PrefixLengths")] IReadOnlyList<int> IPv4PrefixLengths,
    IReadOnlyList<string> Gateways);

public sealed record NetworkCandidateView(string Address, int? Port, string? Protocol, NetworkInterfaceView Interface,
    DateTime Timestamp, string Type, string? UnverifiedManufacturer, string? MacAddress,
    IReadOnlyList<int> ObservedOpenPorts, IReadOnlyList<string> EvidenceSources, IReadOnlyList<string> ProtocolHints,
    string Reachability, string? SuggestedAction, string Subnet, DateTime FirstObservedAt, DateTime LastObservedAt);
