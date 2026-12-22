using System.Collections.Generic;
using System.Net;
using System.Threading;
using System.Threading.Tasks;

namespace AttendanceSystem.Application.Common.Network.Discovery;

public interface IDiscoveryProvider
{
    Task<IEnumerable<NetworkCandidate>> DiscoverAsync(
        NetworkInterfaceInfo interfaceInfo,
        CancellationToken cancellationToken);
}

public record NetworkCandidate
{
    public IPAddress Address { get; }
    public int? Port { get; }
    public string? Protocol { get; }
    public NetworkInterfaceInfo Interface { get; }
    public DateTime Timestamp { get; }
    public CandidateType Type { get; }
    public string? UnverifiedManufacturer { get; }

    public NetworkCandidate(
        IPAddress address,
        int? port,
        string? protocol,
        NetworkInterfaceInfo @interface,
        CandidateType type,
        string? unverifiedManufacturer = null)
    {
        Address = address;
        Port = port;
        Protocol = protocol;
        Interface = @interface;
        Timestamp = DateTime.UtcNow;
        Type = type;
        UnverifiedManufacturer = unverifiedManufacturer;
    }
}

public enum CandidateType
{
    UnverifiedNetworkDevice,
    UnverifiedBiometricCandidate,
    // Vendor-specific types added in H02
}
