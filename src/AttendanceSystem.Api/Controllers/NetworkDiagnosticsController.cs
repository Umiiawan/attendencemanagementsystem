using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using AttendanceSystem.Application.Common.Network;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AttendanceSystem.Api.Controllers;

[ApiController]
[Route("api/v1/devices/network")]
public class NetworkDiagnosticsController : ControllerBase
{
    [HttpGet("interfaces")]
    [Authorize(Policy = "AdminOnly")]
    public IActionResult GetInterfaces()
    {
        var interfaces = NetworkInterface.GetAllNetworkInterfaces()
            .Where(ni => ni.OperationalStatus == OperationalStatus.Up)
            .Select(ni => new NetworkInterfaceInfo(ni))
            .Where(info => info.IsEthernet || info.IsWifi)
            .Select(info => new NetworkInterfaceView(info.Id, info.Name, info.Description, info.Status.ToString(),
                info.IsEthernet, info.IsWifi, info.IsActive, info.IPv4Addresses.Select(address => address.ToString()).ToList(),
                info.IPv4SubnetMasks, info.IPv4PrefixLengths, info.Gateways.Select(gateway => gateway.ToString()).ToList()))
            .ToArray();

        return Ok(interfaces);
    }

    [HttpPost("diagnose")]
    [Authorize(Policy = "AdminOnly")]
    public IActionResult Diagnose([FromBody] NetworkDiagnoseRequest request)
    {
        var interfaces = NetworkInterface.GetAllNetworkInterfaces()
            .Where(ni => ni.OperationalStatus == OperationalStatus.Up)
            .Select(ni => new NetworkInterfaceInfo(ni))
            .ToArray();

        var selectedInterface = interfaces.FirstOrDefault(i => i.Id == request.InterfaceId);
        if (selectedInterface is null)
            return NotFound(new { error = "Interface not found." });

        NetworkDiagnosticResult result;
        if (string.Equals(request.ConnectionType, "direct-ethernet", StringComparison.OrdinalIgnoreCase))
        {
            result = NetworkDiagnostics.DiagnoseDirectEthernet(
                selectedInterface,
                request.DeviceAddress,
                request.DevicePrefixLength ?? 24);
        }
        else
        {
            result = NetworkDiagnostics.DiagnoseSameNetwork(selectedInterface, request.DeviceAddress);
        }

        IpRecommendation? recommendation = null;
        if (result.Status == NetworkDiagnosticStatus.DifferentSubnet && request.DeviceAddress is not null)
        {
            var otherInterfaceAddresses = interfaces
                .Where(i => i.Id != request.InterfaceId)
                .SelectMany(i => i.IPv4Addresses)
                .ToList();

            recommendation = IpRecommendationEngine.Recommend(
                selectedInterface,
                request.DeviceAddress,
                request.DevicePrefixLength ?? 24,
                otherInterfaceAddresses);
        }

        return Ok(new
        {
            Status = result.Status.ToString(),
            result.Message,
            result.TechnicalDetails,
            Recommendation = recommendation
        });
    }

    public record NetworkDiagnoseRequest(
        string InterfaceId,
        string ConnectionType,
        IPAddress? DeviceAddress,
        int? DevicePrefixLength);
}
