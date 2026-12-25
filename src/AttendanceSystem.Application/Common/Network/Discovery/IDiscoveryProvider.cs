using System;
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

public enum CandidateType
{
    UnverifiedNetworkDevice,
    UnverifiedBiometricCandidate,
    KnownRegisteredDevice,
    UnreachableKnownDevice,
    IdentificationPending
}

/// <summary>Outcome of a single TCP probe attempt. Distinguishes refusal and timeouts from success.</summary>
public enum ProbeOutcome
{
    Connected,
    Refused,
    TimedOut,
    NetworkUnreachable,
    HostUnreachable,
    Cancelled,
    Unknown
}

public enum CandidateReachability
{
    Reachable,
    Unreachable,
    Unknown
}

/// <summary>Batch scan outcome. <see cref="Completed"/> is false when the scan stopped early
/// (cancellation or deadline) and must not be reported as an exhaustive scan.</summary>
public sealed record DiscoveryBatch(IReadOnlyList<NetworkCandidate> Candidates, bool Completed);

public record NetworkCandidate
{
    public IPAddress Address { get; }
    public int? Port { get; }
    public string? Protocol { get; }
    public NetworkInterfaceInfo Interface { get; }
    public DateTime Timestamp { get; }
    public CandidateType Type { get; }
    public string? UnverifiedManufacturer { get; }

    // H09.2 additions. All are optional to preserve existing constructor call sites.
    public string? MacAddress { get; init; }
    public string? HostName { get; init; }
    public IReadOnlyList<int> ObservedOpenPorts { get; init; } = Array.Empty<int>();
    public IReadOnlyList<string> EvidenceSources { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> ProtocolHints { get; init; } = Array.Empty<string>();
    public CandidateReachability Reachability { get; init; } = CandidateReachability.Unknown;
    public string? SuggestedAction { get; init; }
    public string Subnet { get; init; } = string.Empty;
    public DateTime FirstObservedAt { get; init; }
    public DateTime LastObservedAt { get; init; }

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
        Type = type;
        UnverifiedManufacturer = unverifiedManufacturer;
        Timestamp = DateTime.UtcNow;
        FirstObservedAt = Timestamp;
        LastObservedAt = Timestamp;
    }
}
