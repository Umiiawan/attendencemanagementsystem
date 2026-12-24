using System.Collections.Generic;
using System.Net;
using System.Threading;
using System.Threading.Tasks;

namespace AttendanceSystem.Application.Common.Network;

/// <summary>A single IPv4 neighbor (ARP / neighbor-table) entry. Evidence only, never proof of connectivity.</summary>
public sealed record NeighborEntry(
    IPAddress Address,
    string? MacAddress,
    string? InterfaceName,
    string State,
    string EvidenceSource);

public interface INeighborTableProvider
{
    Task<IReadOnlyList<NeighborEntry>> GetNeighborsAsync(CancellationToken cancellationToken = default);
}
