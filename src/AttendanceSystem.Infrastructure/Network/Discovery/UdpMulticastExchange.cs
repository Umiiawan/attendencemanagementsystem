using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace AttendanceSystem.Infrastructure.Network.Discovery;

/// <summary>
/// Bounded UDP multicast exchange: binds to the interface source address, sends one datagram to a
/// link-local multicast group, and collects a limited number of limited-size responses within a timeout.
/// </summary>
internal static class UdpMulticastExchange
{
    public static async Task<IReadOnlyList<(byte[] Data, IPEndPoint Source)>> SendAndCollectAsync(
        IPAddress localAddress,
        IPAddress multicastAddress,
        int port,
        byte[] payload,
        TimeSpan timeout,
        int maxResponses,
        int maxResponseBytes,
        CancellationToken cancellationToken)
    {
        var results = new List<(byte[] Data, IPEndPoint Source)>();
        if (payload.Length == 0) return results;

        using var client = new UdpClient(new IPEndPoint(localAddress, 0));
        try { client.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastTimeToLive, 1); }
        catch (SocketException) { /* best effort, stays link-local */ }

        try
        {
            await client.SendAsync(payload, payload.Length, new IPEndPoint(multicastAddress, port));
        }
        catch (SocketException)
        {
            return results;
        }

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(timeout);
        var token = timeoutCts.Token;
        var totalBytes = 0;

        try
        {
            while (results.Count < maxResponses && totalBytes < maxResponseBytes)
            {
                var received = await client.ReceiveAsync(token);
                if (received.Buffer.Length == 0 || received.Buffer.Length > maxResponseBytes) continue;
                totalBytes += received.Buffer.Length;
                results.Add((received.Buffer, received.RemoteEndPoint));
            }
        }
        catch (OperationCanceledException) { /* timeout or caller cancellation */ }
        catch (SocketException) { /* socket closed / ICMP error */ }

        return results;
    }
}
