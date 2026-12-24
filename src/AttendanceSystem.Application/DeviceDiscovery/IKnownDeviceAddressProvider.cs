using System.Collections.Generic;
using System.Net;
using System.Threading;
using System.Threading.Tasks;

namespace AttendanceSystem.Application.DeviceDiscovery;

/// <summary>Provides the IPv4 addresses of previously registered devices for discovery prioritization.</summary>
public interface IKnownDeviceAddressProvider
{
    Task<IReadOnlyCollection<IPAddress>> GetKnownAddressesAsync(CancellationToken cancellationToken = default);
}
