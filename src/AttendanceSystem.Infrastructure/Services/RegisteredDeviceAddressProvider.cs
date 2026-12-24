using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using AttendanceSystem.Application.DeviceDiscovery;
using AttendanceSystem.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AttendanceSystem.Infrastructure.Services;

public sealed class RegisteredDeviceAddressProvider(AppDbContext db) : IKnownDeviceAddressProvider
{
    public async Task<IReadOnlyCollection<IPAddress>> GetKnownAddressesAsync(CancellationToken cancellationToken = default)
    {
        var hosts = await db.Devices.AsNoTracking().Select(x => x.IpAddress).ToListAsync(cancellationToken);
        var addresses = new List<IPAddress>();
        foreach (var host in hosts)
        {
            if (IPAddress.TryParse(host, out var address) && address.AddressFamily == AddressFamily.InterNetwork)
                addresses.Add(address);
        }
        return addresses;
    }
}
