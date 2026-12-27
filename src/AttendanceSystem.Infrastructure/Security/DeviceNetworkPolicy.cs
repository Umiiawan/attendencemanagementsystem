using System.Net;
using System.Net.Sockets;
using AttendanceSystem.Application.Abstractions;
using Microsoft.Extensions.Configuration;

namespace AttendanceSystem.Infrastructure.Security;

/// <summary>
/// Restricts device destinations to legitimate local networks. By default only loopback, RFC1918, link-local
/// and unique-local addresses are allowed, plus explicitly configured device hostnames pinned to literal endpoints. Public internet
/// destinations are rejected unless an administrator deliberately enables them.
/// </summary>
public sealed class DeviceNetworkPolicy : IDeviceNetworkPolicy
{
    private readonly HashSet<string> _allowedHostnames;
    private readonly bool _allowPublic;
    private readonly Dictionary<string, string> _pins;

    /// <summary>Configuration-driven constructor used by dependency injection.</summary>
    public DeviceNetworkPolicy(IConfiguration configuration)
    {
        _allowedHostnames = (configuration.GetSection("Devices:AllowedHostnames").Get<string[]>() ?? [])
            .Select(x => x.Trim().ToLowerInvariant()).Where(x => x.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase);
        _allowPublic = configuration.GetValue<bool>("Devices:AllowPublicAddresses");
        _pins = new(StringComparer.OrdinalIgnoreCase);
        foreach (var pin in configuration.GetSection("Devices:HostnamePins").GetChildren())
            if (pin.Value is { } value) _pins[pin.Key] = value;
    }

    /// <summary>Explicit configuration used by tests and by callers that already resolved the allowlist.</summary>
    public DeviceNetworkPolicy(IEnumerable<string>? allowedHostnames, bool allowPublic, IReadOnlyDictionary<string, string>? pins = null)
    {
        _allowedHostnames = (allowedHostnames ?? []).Select(x => x.Trim().ToLowerInvariant()).Where(x => x.Length > 0)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        _allowPublic = allowPublic;
        _pins = new(StringComparer.OrdinalIgnoreCase);
        if (pins is not null) foreach (var pin in pins) _pins[pin.Key] = pin.Value;
    }

    public DeviceNetworkDecision Validate(string host)
    {
        if (string.IsNullOrWhiteSpace(host)) return new(false, "Device address is required.");
        var value = host.Trim();

        if (IPAddress.TryParse(value, out var address))
        {
            if (address.AddressFamily == AddressFamily.InterNetworkV6 && address.IsIPv4MappedToIPv6)
                address = address.MapToIPv4();
            if (_allowPublic || IsLocal(address)) return new(true, string.Empty);
            return new(false, "Device address is a public internet address. Local devices must use a private, loopback or link-local address, or the administrator must explicitly allow public addresses.");
        }

        if (!_allowedHostnames.Contains(value.ToLowerInvariant()))
            return new(false, "Device hostname is not in the configured allowlist (Devices:AllowedHostnames). Use an IP address for local devices.");
        if (Uri.CheckHostName(value) != UriHostNameType.Dns ||
            !_pins.TryGetValue(value, out var pin) || !IPAddress.TryParse(pin, out var endpoint))
            return new(false, "Device hostname requires an administrator-configured literal IP pin (Devices:HostnamePins).");
        // Hostname connections never consult DNS. Even with public literal addresses enabled,
        // hostname pins are local-only; avoid wildcard, multicast and public DNS endpoints.
        if (endpoint.IsIPv4MappedToIPv6) endpoint = endpoint.MapToIPv4();
        if (!IsLocal(endpoint)) return new(false, "Device hostname pin must be a local address.");
        return new(true, string.Empty, endpoint.ToString());
    }

    private static bool IsLocal(IPAddress address)
    {
        if (IPAddress.IsLoopback(address)) return true;
        if (address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any)) return false;
        var bytes = address.GetAddressBytes();
        return address.AddressFamily switch
        {
            AddressFamily.InterNetwork => bytes[0] switch
            {
                10 => true,
                172 => bytes[1] >= 16 && bytes[1] <= 31,
                192 => bytes[1] == 168,
                169 => bytes[1] == 254,
                127 => true,
                _ => false
            },
            AddressFamily.InterNetworkV6 => address.IsIPv6LinkLocal || address.IsIPv6SiteLocal || (bytes[0] & 0xFE) == 0xFC,
            _ => false
        };
    }
}
