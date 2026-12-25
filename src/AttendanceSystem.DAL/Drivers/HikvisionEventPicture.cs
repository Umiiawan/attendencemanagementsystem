using System.Net;
using AttendanceSystem.Application.Common.Network;

namespace AttendanceSystem.DAL.Drivers;

/// <summary>Only an event-provided picture at the registered device's exact local origin.</summary>
public static class HikvisionEventPicture
{
    public static bool TryResolve(DeviceConnection connection, string? value, out Uri uri)
    {
        uri = null!;
        if (string.IsNullOrWhiteSpace(value) || value.Length > 2048 ||
            !IPAddress.TryParse(connection.IpAddress, out var address) || IPAddress.IsLoopback(address) ||
            !SubnetCalculator.IsPrivateOrLinkLocal(address) ||
            !BoundedDeviceHttpClient.TryBuildUri(connection, "/", out var origin, out _) ||
            !Uri.TryCreate(origin, value, out var candidate) || candidate.Scheme != origin.Scheme ||
            candidate.Host != origin.Host || candidate.Port != origin.Port ||
            candidate.UserInfo.Length != 0 || candidate.Fragment.Length != 0 || candidate.AbsolutePath == "/")
            return false;
        uri = candidate;
        return true;
    }

    public static async Task<byte[]?> DownloadAsync(DeviceConnection connection, string value, CancellationToken ct, HttpMessageHandler? handler = null)
    {
        if (!TryResolve(connection, value, out var uri)) return null;
        using var transport = new BoundedDeviceHttpClient(Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance, handler);
        return await transport.GetImageAsync(connection, uri, ct);
    }
}
