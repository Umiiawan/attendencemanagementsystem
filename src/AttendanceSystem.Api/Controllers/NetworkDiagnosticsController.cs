using System.Net;
using AttendanceSystem.Application.Common.Network;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AttendanceSystem.Api.Controllers;

[ApiController]
[Route("api/v1/devices/network")]
public class NetworkDiagnosticsController : ControllerBase
{
    private readonly INetworkInterfaceMonitor _interfaces;

    public NetworkDiagnosticsController(INetworkInterfaceMonitor interfaces) => _interfaces = interfaces;

    [HttpGet("interfaces")]
    [Authorize(Policy = "AdminOnly")]
    public IActionResult GetInterfaces()
        => Ok(EligibleInterfaces().Select(ToView).ToArray());

    [HttpPost("diagnose")]
    [Authorize(Policy = "AdminOnly")]
    public IActionResult Diagnose([FromBody] NetworkDiagnoseRequest request)
    {
        IPAddress? deviceAddress = null;
        if (!string.IsNullOrWhiteSpace(request.DeviceAddress) && (!IPAddress.TryParse(request.DeviceAddress, out deviceAddress) || deviceAddress.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork))
            return BadRequest(new { error = "DeviceAddress must be a valid IP address." });

        if (request.DevicePrefixLength is < 1 or > 32)
            return BadRequest(new { error = "Device prefix must be between 1 and 32." });
        var interfaces = EligibleInterfaces().ToArray();

        var selectedInterface = interfaces.FirstOrDefault(i => i.Id == request.InterfaceId);
        if (selectedInterface is null)
            return NotFound(new { error = "Interface not found." });

        NetworkDiagnosticResult result;
        if (string.Equals(request.ConnectionType, "direct-ethernet", StringComparison.OrdinalIgnoreCase))
        {
            result = NetworkDiagnostics.DiagnoseDirectEthernet(
                selectedInterface,
                deviceAddress,
                request.DevicePrefixLength ?? 24);
        }
        else
        {
            result = NetworkDiagnostics.DiagnoseSameNetwork(selectedInterface, deviceAddress);
        }

        IpRecommendation? recommendation = null;
        if (result.Status == NetworkDiagnosticStatus.DifferentSubnet && deviceAddress is not null &&
            string.Equals(request.ConnectionType, "direct-ethernet", StringComparison.OrdinalIgnoreCase) &&
            request.DevicePrefixLength.HasValue && !interfaces.Any(i => i.SourceFor(deviceAddress) is not null))
        {
            var otherInterfaceAddresses = interfaces
                .Where(i => i.Id != request.InterfaceId)
                .SelectMany(i => i.IPv4Addresses)
                .ToList();

            recommendation = IpRecommendationEngine.Recommend(
                selectedInterface,
                deviceAddress,
                request.DevicePrefixLength ?? 24,
                otherInterfaceAddresses);
        }

        return Ok(new
        {
            Status = result.Status.ToString(),
            result.Message,
            result.TechnicalDetails,
            Recommendation = recommendation is null ? null : new
            {
                Address = recommendation.Address.ToString(),
                recommendation.PrefixLength,
                recommendation.Reason,
                recommendation.ConflictChecked,
                recommendation.Warning
            }
        });
    }

    private IEnumerable<NetworkInterfaceInfo> EligibleInterfaces()
        => _interfaces.GetActiveInterfaces().Where(info => info.CanDiscover);

    private static NetworkInterfaceView ToView(NetworkInterfaceInfo info) => new(
        info.Id, info.Name, info.Description, info.Status.ToString(), info.IsEthernet, info.IsWifi, info.IsActive,
        info.IPv4Addresses.Select(address => address.ToString()).ToList(),
        info.IPv4SubnetMasks, info.IPv4PrefixLengths,
        info.Gateways.Select(gateway => gateway.ToString()).ToList());

    public record NetworkDiagnoseRequest(
        string InterfaceId,
        string ConnectionType,
        string? DeviceAddress,
        int? DevicePrefixLength);
}
