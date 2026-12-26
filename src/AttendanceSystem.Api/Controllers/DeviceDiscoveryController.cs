using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using AttendanceSystem.Application.DeviceDiscovery;
using AttendanceSystem.Application.DeviceFingerprinting;
using AttendanceSystem.Application.Common.Network;
using AttendanceSystem.Application.Common.Network.Discovery;
using AttendanceSystem.Application.DTOs.Devices;
using AttendanceSystem.Application.Services;
using AttendanceSystem.Application.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AttendanceSystem.Api.Controllers;

[ApiController]
[Route("api/v1/devices/discovery")]
[Authorize]
public class DeviceDiscoveryController : ControllerBase
{
    private static readonly HashSet<int> IdentificationPorts = new(BoundedNetworkDiscovery.DefaultPorts);

    private readonly IDiscoveryCoordinator _coordinator;
    private readonly INetworkInterfaceMonitor _interfaceMonitor;
    private readonly IDiscoverySettingsService _settings;
    private readonly IKnownDeviceAddressProvider _knownDevices;
    private readonly IDeviceFingerprintingService _fingerprinting;
    private readonly IMacOuiRegistry _macOui;
    private readonly IIdentificationGuard _identificationGuard;
    private readonly IEnumerable<IProtocolIdentificationProvider> _protocolProviders;
    private readonly IDeviceService _devices;

    public DeviceDiscoveryController(
        IDiscoveryCoordinator coordinator,
        INetworkInterfaceMonitor interfaceMonitor,
        IDiscoverySettingsService settings,
        IKnownDeviceAddressProvider knownDevices,
        IDeviceFingerprintingService fingerprinting,
        IMacOuiRegistry macOui,
        IIdentificationGuard identificationGuard,
        IEnumerable<IProtocolIdentificationProvider> protocolProviders,
        IDeviceService devices)
    {
        _coordinator = coordinator;
        _interfaceMonitor = interfaceMonitor;
        _settings = settings;
        _knownDevices = knownDevices;
        _fingerprinting = fingerprinting;
        _macOui = macOui;
        _identificationGuard = identificationGuard;
        _protocolProviders = protocolProviders;
        _devices = devices;
    }

    [HttpGet("settings"), Authorize(Policy = PermissionPolicies.DevicesDiscovery)]
    public async Task<IActionResult> GetSettings(CancellationToken cancellationToken)
        => Ok(await _settings.GetAsync(cancellationToken));

    [HttpPut("settings"), Authorize(Policy = "AdminOnly")]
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

    [HttpGet("interfaces"), Authorize(Policy = PermissionPolicies.DevicesDiscovery)]
    public IActionResult GetNetworkInterfaces()
    {
        var interfaces = _interfaceMonitor.GetActiveInterfaces().Where(i => i.CanDiscover).Select(ToView);
        return Ok(interfaces);
    }

    [HttpPost("scan"), Authorize(Policy = PermissionPolicies.DevicesDiscovery)]
    public async Task<IActionResult> StartScan([FromBody] StartScanRequest request, CancellationToken cancellationToken)
    {
        var settings = await _settings.GetAsync(cancellationToken);
        var authorized = settings.AuthorizedInterfaceIds.ToHashSet(StringComparer.Ordinal);
        var requested = request.InterfaceIds?.ToHashSet(StringComparer.Ordinal) ?? authorized;
        if (requested.Count == 0 || requested.Any(id => !authorized.Contains(id)))
            return BadRequest(new { error = "Select an authorized network interface before scanning." });
        var interfaces = _interfaceMonitor.GetActiveInterfaces().Where(ni => requested.Contains(ni.Id) && ni.CanDiscover).ToList();
        if (interfaces.Count != requested.Count)
            return BadRequest(new { error = "A selected network interface is no longer active." });

        var knownAddresses = await _knownDevices.GetKnownAddressesAsync(cancellationToken);
        var result = await _coordinator.StartScanAsync(interfaces, cancellationToken, knownAddresses);
        return result.Success ? Ok(result) : BadRequest(result.Message);
    }

    [HttpPost("cancel"), Authorize(Policy = PermissionPolicies.DevicesDiscovery)]
    public async Task<IActionResult> CancelScan(CancellationToken cancellationToken)
    {
        await _coordinator.CancelScanAsync();
        return Ok();
    }

    [HttpGet("status"), Authorize(Policy = PermissionPolicies.DevicesDiscovery)]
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

    [HttpGet("results"), Authorize(Policy = PermissionPolicies.DevicesDiscovery)]
    public IActionResult GetScanResults()
    {
        var results = _coordinator.GetScanResults().Select(candidate => new NetworkCandidateView(
            candidate.Address.ToString(), candidate.Port, candidate.Protocol, ToView(candidate.Interface),
            candidate.Timestamp, candidate.Type.ToString(), candidate.UnverifiedManufacturer,
            candidate.MacAddress, candidate.ObservedOpenPorts, candidate.EvidenceSources, candidate.ProtocolHints,
            candidate.Reachability.ToString(), candidate.SuggestedAction, candidate.Subnet,
            candidate.FirstObservedAt, candidate.LastObservedAt, candidate.HostName));
        return Ok(results);
    }

    /// <summary>
    /// Read-only protocol identification for a validated local candidate. Re-validates the destination
    /// (private/link-local, inside the selected interface's subnet), never scans public ranges, and
    /// never guesses credentials. Follow-up adapters are limited to registered, documented protocol providers.
    /// </summary>
    [HttpPost("identify"), Authorize(Policy = PermissionPolicies.DevicesDiscovery)]
    public async Task<IActionResult> Identify([FromBody] IdentifyDeviceRequest request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Address) || !IPAddress.TryParse(request.Address, out var address)
            || address.AddressFamily != AddressFamily.InterNetwork)
            return BadRequest(new { error = "Address must be a valid IPv4 address." });
        if (string.IsNullOrWhiteSpace(request.InterfaceId))
            return BadRequest(new { error = "InterfaceId is required." });

        var interfaceInfo = _interfaceMonitor.GetActiveInterfaces().FirstOrDefault(i => i.Id == request.InterfaceId);
        if (interfaceInfo is null)
            return NotFound(new { error = "Interface not found." });
        if (!(await _settings.GetAsync(cancellationToken)).AuthorizedInterfaceIds.Contains(interfaceInfo.Id))
            return BadRequest(new { error = "Interface is not authorized for discovery." });

        if (!SubnetCalculator.IsPrivateOrLinkLocal(address) || address.Equals(IPAddress.Loopback))
            return BadRequest(new { error = "Refusing to identify a public or loopback address." });
        if (!IsWithinInterface(interfaceInfo, address))
            return BadRequest(new { error = "Address is outside the selected interface's authorized subnet." });

        // Prefer server-observed scan evidence over arbitrary client-provided values.
        var serverCandidate = _coordinator.GetScanResults().FirstOrDefault(c =>
            c.Address.Equals(address) && string.Equals(c.Interface.Id, interfaceInfo.Id, StringComparison.Ordinal));
        if (serverCandidate is null)
            return BadRequest(new { error = "Run an authorized scan before identifying this address." });
        var sourcePorts = serverCandidate.ObservedOpenPorts;
        var ports = sourcePorts.Where(IdentificationPorts.Contains).Distinct().ToList();
        if (ports.Count == 0)
            return BadRequest(new { error = "No valid observed open ports were supplied for this candidate." });

        var cacheKey = $"{interfaceInfo.Id}|{address}|{string.Join(',', ports)}";
        var userKey = User.FindFirst("sub")?.Value ?? User.Identity?.Name ?? "anonymous";
        var permit = await _identificationGuard.TryAcquireAsync(userKey, address.ToString(), cancellationToken);
        if (!permit.Acquired)
        {
            var retrySeconds = Math.Max(1, (int)Math.Ceiling(permit.RetryAfter.TotalSeconds));
            Response.Headers["Retry-After"] = retrySeconds.ToString();
            return StatusCode(StatusCodes.Status429TooManyRequests,
                new { error = "Identification rate limit exceeded; retry later.", retryAfterSeconds = retrySeconds });
        }

        try
        {
            if (_identificationGuard.TryGetCached(cacheKey, out var cached))
                return Ok(ToView(cached));
            var hints = ports.Select(PortHint).ToList();
            var candidate = new NetworkCandidate(address, ports[0], hints[0], interfaceInfo, CandidateType.UnverifiedBiometricCandidate)
            {
                ObservedOpenPorts = ports,
                ProtocolHints = hints,
                Reachability = CandidateReachability.Reachable,
                EvidenceSources = new[] { serverCandidate is not null ? "scan-results" : "identify-request" },
                MacAddress = serverCandidate?.MacAddress
            };

            var fingerprint = await _fingerprinting.FingerprintAsync(candidate, cancellationToken);
            _identificationGuard.StoreCache(cacheKey, fingerprint);
            return Ok(ToView(fingerprint));
        }
        finally
        {
            _identificationGuard.Release();
        }
    }

    /// <summary>
    /// Read-only authentication verification for a validated local candidate. Uses only caller-supplied
    /// credentials (never defaults or brute force), never persists credentials, never caches the result
    /// across credential submissions, and returns no credentials. Registration still uses the existing
    /// authorized device workflow.
    /// </summary>
    [HttpPost("authenticate"), Authorize(Policy = PermissionPolicies.DevicesDiscovery)]
    public async Task<IActionResult> Authenticate([FromBody] AuthenticateDeviceRequest request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Address) || !IPAddress.TryParse(request.Address, out var address)
            || address.AddressFamily != AddressFamily.InterNetwork)
            return BadRequest(new { error = "Address must be a valid IPv4 address." });
        if (string.IsNullOrWhiteSpace(request.InterfaceId))
            return BadRequest(new { error = "InterfaceId is required." });
        if (string.IsNullOrWhiteSpace(request.Protocol))
            return BadRequest(new { error = "Protocol is required." });

        var interfaceInfo = _interfaceMonitor.GetActiveInterfaces().FirstOrDefault(i => i.Id == request.InterfaceId);
        if (interfaceInfo is null)
            return NotFound(new { error = "Interface not found." });
        if (!(await _settings.GetAsync(cancellationToken)).AuthorizedInterfaceIds.Contains(interfaceInfo.Id))
            return BadRequest(new { error = "Interface is not authorized for discovery." });
        if (!SubnetCalculator.IsPrivateOrLinkLocal(address) || address.Equals(IPAddress.Loopback))
            return BadRequest(new { error = "Refusing to authenticate a public or loopback address." });
        if (!IsWithinInterface(interfaceInfo, address))
            return BadRequest(new { error = "Address is outside the selected interface's authorized subnet." });

        var provider = _protocolProviders.FirstOrDefault(p =>
            string.Equals(p.Protocol, request.Protocol, StringComparison.OrdinalIgnoreCase) && p.SupportsAuthentication);
        if (provider is null)
            return BadRequest(new { error = "Authentication is not supported for the requested protocol." });

        // The requested port is validated against server-observed candidate ports and the provider port registry.
        var candidate = _coordinator.GetScanResults().FirstOrDefault(c =>
            c.Address.Equals(address) && string.Equals(c.Interface.Id, interfaceInfo.Id, StringComparison.Ordinal));
        if (candidate is null)
            return BadRequest(new { error = "Run an authorized scan before authenticating this address." });
        var port = candidate.ObservedOpenPorts.FirstOrDefault(p => provider.RelevantPorts.Contains(p) && (request.Port is null || request.Port == p));
        if (port == 0)
            return BadRequest(new { error = "The requested protocol has no observed port on this candidate." });

        var userKey = User.FindFirst("sub")?.Value ?? User.Identity?.Name ?? "anonymous";
        var permit = await _identificationGuard.TryAcquireAsync(userKey, address.ToString(), cancellationToken);
        if (!permit.Acquired)
        {
            var retrySeconds = Math.Max(1, (int)Math.Ceiling(permit.RetryAfter.TotalSeconds));
            Response.Headers["Retry-After"] = retrySeconds.ToString();
            return StatusCode(StatusCodes.Status429TooManyRequests,
                new { error = "Authentication rate limit exceeded; retry later.", retryAfterSeconds = retrySeconds });
        }

        try
        {
            var credentials = new DeviceAuthenticationCredentials(
                string.IsNullOrWhiteSpace(request.Username) ? null : request.Username,
                string.IsNullOrWhiteSpace(request.Password) ? null : request.Password,
                string.IsNullOrWhiteSpace(request.CommunicationKey) ? null : request.CommunicationKey);
            var outcome = await provider.AuthenticateAsync(address, port, interfaceInfo, credentials, cancellationToken);
            return Ok(new AuthenticationOutcomeView(
                outcome.Succeeded, outcome.ErrorCode, outcome.ErrorMessage, outcome.Protocol,
                outcome.Metadata is null ? null : new DeviceIdentityMetadataView(outcome.Metadata.Manufacturer,
                    outcome.Metadata.Model, outcome.Metadata.SerialNumber, outcome.Metadata.FirmwareVersion, outcome.Metadata.MacAddress),
                outcome.AuthenticationRequirement, outcome.AttendanceCapable, outcome.AccessEventsCapable));
        }
        finally
        {
            _identificationGuard.Release();
        }
    }

    /// <summary>Administrator approval with a fresh read-only protocol check before secure credential storage.</summary>
    [HttpPost("register-verified"), Authorize(Policy = "AdminOnly")]
    public async Task<IActionResult> RegisterVerified([FromBody] VerifiedRegistrationRequest request, CancellationToken cancellationToken)
    {
        if (!request.Approved || request.Device is null)
            return BadRequest(new { error = "Explicit administrator approval is required." });
        if (!IPAddress.TryParse(request.Address, out var address) || address.AddressFamily != AddressFamily.InterNetwork
            || !SubnetCalculator.IsPrivateOrLinkLocal(address) || address.Equals(IPAddress.Loopback))
            return BadRequest(new { error = "A private IPv4 candidate address is required." });
        var settings = await _settings.GetAsync(cancellationToken);
        var interfaceInfo = _interfaceMonitor.GetActiveInterfaces().FirstOrDefault(i => i.Id == request.InterfaceId);
        if (interfaceInfo is null || !settings.AuthorizedInterfaceIds.Contains(interfaceInfo.Id)
            || !IsWithinInterface(interfaceInfo, address))
            return BadRequest(new { error = "The candidate is outside an authorized interface." });
        var provider = _protocolProviders.FirstOrDefault(p => string.Equals(p.Protocol, request.Protocol, StringComparison.OrdinalIgnoreCase));
        if (provider is null)
            return BadRequest(new { error = "The requested protocol has no implemented adapter." });
        var candidate = _coordinator.GetScanResults().FirstOrDefault(c => c.Address.Equals(address) && c.Interface.Id == interfaceInfo.Id);
        var port = candidate?.ObservedOpenPorts.FirstOrDefault(p => provider.RelevantPorts.Contains(p) && (request.Port is null || request.Port == p)) ?? 0;
        if (port == 0)
            return BadRequest(new { error = "A fresh scan with the protocol port is required." });

        var userKey = User.FindFirst("sub")?.Value ?? User.Identity?.Name ?? "anonymous";
        var permit = await _identificationGuard.TryAcquireAsync(userKey, address.ToString(), cancellationToken);
        if (!permit.Acquired)
        {
            var retrySeconds = Math.Max(1, (int)Math.Ceiling(permit.RetryAfter.TotalSeconds));
            Response.Headers["Retry-After"] = retrySeconds.ToString();
            return StatusCode(StatusCodes.Status429TooManyRequests, new { error = "Verification rate limit exceeded.", retryAfterSeconds = retrySeconds });
        }
        try
        {
            if (provider.RegistrationBrand is null)
                return BadRequest(new { error = "This protocol is available for read-only diagnostics only." });
            var supplied = request.Device.Credentials;
            // A previously verified ZKTeco key is checked directly in a fresh session.
            var directAuth = provider.Protocol == "zkteco" && !string.IsNullOrWhiteSpace(supplied?.CommunicationKey);
            var identified = directAuth ? null : await provider.IdentifyAsync(address, port, interfaceInfo, cancellationToken);
            var verified = identified?.Verified ?? false;
            var verifiedModel = identified?.Model;
            var verifiedSerial = identified?.SerialNumber;
            var attendanceCapable = identified?.Capabilities.Contains("attendance-retrieval:adapter-supported") == true;
            var accessEventsCapable = identified?.Capabilities.Contains("access-event-retrieval:adapter-supported") == true;
            if (directAuth || (!verified && identified?.AuthenticationRequirement is not null && provider.SupportsAuthentication))
            {
                var credentials = request.Device.Credentials;
                if (credentials is null)
                    return BadRequest(new { error = "Device credentials are required to verify this protocol." });
                var outcome = await provider.AuthenticateAsync(address, port, interfaceInfo,
                    new DeviceAuthenticationCredentials(credentials.Username, credentials.Password, credentials.CommunicationKey), cancellationToken);
                if (!outcome.Succeeded)
                    return BadRequest(new { error = outcome.ErrorMessage ?? "Protocol verification failed.", code = outcome.ErrorCode });
                verified = outcome.Succeeded;
                verifiedModel = outcome.Metadata?.Model;
                verifiedSerial = outcome.Metadata?.SerialNumber;
                attendanceCapable = outcome.AttendanceCapable;
                accessEventsCapable = outcome.AccessEventsCapable;
            }
            if (!verified)
                return BadRequest(new { error = "The device protocol could not be verified; use manual registration if appropriate." });
            if (!attendanceCapable && !accessEventsCapable)
                return BadRequest(new { error = "This verified protocol does not establish a supported attendance or access-event device family." });

            var brand = provider.RegistrationBrand;
            if (brand is null) return BadRequest(new { error = "The verified protocol has no registered adapter." });
            if (verifiedModel?.Length > 50 || verifiedSerial?.Length > 100)
                return BadRequest(new { error = "Verified device metadata exceeds registration limits." });
            var device = request.Device with
            {
                Brand = brand,
                Model = verifiedModel ?? request.Device.Model,
                SerialNumber = verifiedSerial ?? request.Device.SerialNumber,
                IpAddress = address.ToString(),
                Port = port,
                Protocol = provider.RegistrationTransport(port)
            };
            var result = await _devices.CreateAsync(device, cancellationToken);
            return result.IsSuccess
                ? Created($"/api/v1/devices/{result.Value!.Id}", new { device = result.Value, protocolVerified = true, attendanceRetrievalVerified = false, accessEventsCapable })
                : BadRequest(new { error = result.Error, code = result.ErrorCode });
        }
        finally
        {
            _identificationGuard.Release();
        }
    }

    private static DeviceFingerprintView ToView(DeviceFingerprint fingerprint) => new(
        fingerprint.Address, fingerprint.InterfaceId, fingerprint.State.ToString(), fingerprint.Confidence.ToString(),
        fingerprint.Manufacturer, fingerprint.ManufacturerHint, fingerprint.Model, fingerprint.SerialNumber,
        fingerprint.FirmwareVersion, fingerprint.MacAddress, fingerprint.DetectedProtocols,
        fingerprint.Evidence.Select(e => new DeviceEvidenceView(e.Key, e.Source, e.Kind.ToString(), e.Value, e.ObservedAt, e.Port)).ToList(),
        fingerprint.Capabilities, fingerprint.AuthenticationRequirement, fingerprint.SuggestedAction, fingerprint.IdentifiedAt,
        fingerprint.Stage.ToString());

    /// <summary>Administrator-controlled offline MAC OUI database import (validated CSV, bounded size, local only).</summary>
    [HttpPost("oui"), Authorize(Policy = "AdminOnly")]
    public async Task<IActionResult> ImportMacOui(IFormFile? file, CancellationToken cancellationToken)
    {
        if (file is null || file.Length == 0)
            return BadRequest(new { error = "A CSV manufacturer database is required." });
        try
        {
            await using var stream = file.OpenReadStream();
            var count = await _macOui.ImportAsync(stream, cancellationToken);
            return Ok(new { count });
        }
        catch (ArgumentException exception)
        {
            return BadRequest(new { error = exception.Message });
        }
        catch (IOException)
        {
            return BadRequest(new { error = "The manufacturer database could not be stored." });
        }
    }

    [HttpGet("oui"), Authorize(Policy = PermissionPolicies.DevicesDiscovery)]
    public IActionResult GetMacOuiStatus() => Ok(new { count = _macOui.Count });

    private static bool IsWithinInterface(NetworkInterfaceInfo info, IPAddress address)
        => info.SourceFor(address) is not null;

    private static string PortHint(int port) => port switch
    {
        4370 => "zkteco-tcp",
        37777 => "dahua-tcp",
        5011 => "anviz-local-api-hint",
        443 => "https",
        80 => "http",
        8000 or 8080 => "http-alt",
        _ => $"tcp-{port}"
    };

    private static NetworkInterfaceView ToView(NetworkInterfaceInfo ni) => new(
        ni.Id, ni.Name, ni.Description, ni.Status.ToString(), ni.IsEthernet, ni.IsWifi, ni.IsActive,
        ni.IPv4Addresses.Select(a => a.ToString()).ToList(),
        ni.IPv4SubnetMasks, ni.IPv4PrefixLengths,
        ni.Gateways.Select(g => g.ToString()).ToList());
}

public record StartScanRequest(List<string>? InterfaceIds);

public sealed record IdentifyDeviceRequest(string Address, string InterfaceId, IReadOnlyList<int>? ObservedOpenPorts, string? MacAddress);

public sealed record DeviceEvidenceView(string Key, string Source, string Kind, string? Value, DateTime ObservedAt, int? Port);

public sealed record DeviceFingerprintView(string Address, string? InterfaceId, string State, string Confidence,
    string? Manufacturer, string? ManufacturerHint, string? Model, string? SerialNumber, string? FirmwareVersion,
    string? MacAddress, IReadOnlyList<string> DetectedProtocols, IReadOnlyList<DeviceEvidenceView> Evidence,
    IReadOnlyList<string> Capabilities, string? AuthenticationRequirement, string? SuggestedAction, DateTime IdentifiedAt,
    string Stage);

public sealed record AuthenticateDeviceRequest(string Address, string InterfaceId, string Protocol, string? Username, string? Password, string? CommunicationKey, int? Port = null);

public sealed record VerifiedRegistrationRequest(string Address, string InterfaceId, string Protocol, bool Approved, CreateDeviceRequest? Device, int? Port = null);

public sealed record DeviceIdentityMetadataView(string? Manufacturer, string? Model, string? SerialNumber, string? FirmwareVersion, string? MacAddress);

public sealed record AuthenticationOutcomeView(bool Succeeded, string? ErrorCode, string? ErrorMessage, string? Protocol,
    DeviceIdentityMetadataView? Metadata, string? AuthenticationRequirement, bool AttendanceCapable, bool AccessEventsCapable);

public sealed record NetworkInterfaceView(string Id, string Name, string Description, string Status, bool IsEthernet,
    bool IsWifi, bool IsActive,
    [property: System.Text.Json.Serialization.JsonPropertyName("ipv4Addresses")] IReadOnlyList<string> IPv4Addresses,
    [property: System.Text.Json.Serialization.JsonPropertyName("ipv4SubnetMasks")] IReadOnlyList<string> IPv4SubnetMasks,
    [property: System.Text.Json.Serialization.JsonPropertyName("ipv4PrefixLengths")] IReadOnlyList<int> IPv4PrefixLengths,
    IReadOnlyList<string> Gateways);

public sealed record NetworkCandidateView(string Address, int? Port, string? Protocol, NetworkInterfaceView Interface,
    DateTime Timestamp, string Type, string? UnverifiedManufacturer, string? MacAddress,
    IReadOnlyList<int> ObservedOpenPorts, IReadOnlyList<string> EvidenceSources, IReadOnlyList<string> ProtocolHints,
    string Reachability, string? SuggestedAction, string Subnet, DateTime FirstObservedAt, DateTime LastObservedAt,
    string? HostName);
