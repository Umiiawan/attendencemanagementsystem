using System.Net;

namespace AttendanceSystem.DAL;

/// <summary>Transport-level fail-closed guard: a DNS name is never used as a socket destination.</summary>
internal static class DeviceEndpoint
{
    internal static bool TryGetAddress(DeviceConnection connection, out IPAddress address)
    {
        address = IPAddress.None;
        if (IPAddress.TryParse(connection.IpAddress, out var literal))
        {
            // A literal endpoint cannot be redirected by an unrelated pin.
            if (connection.PinnedAddress is not null &&
                (!IPAddress.TryParse(connection.PinnedAddress, out var pin) || !literal.Equals(pin)))
                return false;
            address = literal;
            return true;
        }
        if (Uri.CheckHostName(connection.IpAddress) != UriHostNameType.Dns ||
            !IPAddress.TryParse(connection.PinnedAddress, out var pinned)) return false;
        address = pinned;
        return true;
    }
}
