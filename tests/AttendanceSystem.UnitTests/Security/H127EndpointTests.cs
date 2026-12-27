using System.Net;
using System.Net.Sockets;
using System.Text;
using AttendanceSystem.Application.Abstractions;
using AttendanceSystem.DAL;
using AttendanceSystem.DAL.Drivers;
using AttendanceSystem.Infrastructure.Persistence;
using AttendanceSystem.Infrastructure.Security;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace AttendanceSystem.UnitTests.Security;

public sealed class H127EndpointTests
{
    [Theory]
    [InlineData("8.8.8.8")]
    [InlineData("::ffff:8.8.8.8")]
    [InlineData("0.0.0.0")]
    [InlineData("224.0.0.1")]
    [InlineData("another.local")]
    public void RejectsUnsafePinsEvenWithPublicLiteralOptIn(string pin)
    {
        var policy = new DeviceNetworkPolicy(["reader.local"], true, new Dictionary<string,string> { ["reader.local"] = pin });
        Assert.False(policy.Validate("reader.local").Allowed);
    }

    [Fact]
    public void StoredDeviceConnectionUsesConfiguredPinWithoutDns()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>
        {
            ["Devices:AllowedHostnames:0"] = "reader.invalid",
            ["Devices:HostnamePins:reader.invalid"] = "192.168.1.8"
        }).Build();
        var policy = new DeviceNetworkPolicy(config);
        var resolver = new DeviceCredentialResolver(Mock.Of<IDeviceCredentialProtector>(), NullLogger<DeviceCredentialResolver>.Instance, policy);
        var device = new AppDevice { IpAddress = "reader.invalid", Port = 443, Protocol = "https" };
        var connection = resolver.Connection(device);
        Assert.Equal("192.168.1.8", connection.PinnedAddress);
        Assert.True(DeviceEndpoint.TryGetAddress(connection, out var address));
        Assert.Equal(IPAddress.Parse("192.168.1.8"), address);
        Assert.True(BoundedDeviceHttpClient.TryBuildUri(connection, "/ISAPI/System/deviceInfo", out var uri, out _));
        Assert.Equal("reader.invalid", uri.Host); // Preserve HTTPS certificate identity.
        device.IpAddress = "unapproved.invalid";
        Assert.Throws<InvalidOperationException>(() => resolver.Connection(device));
    }

    [Fact]
    public void TransportRejectsUnpinnedNameAndConflictingLiteralPin()
    {
        var connection = new DeviceConnection("reader.invalid", 443, "https", null, null);
        Assert.False(DeviceEndpoint.TryGetAddress(connection, out _));
        Assert.False(BoundedDeviceHttpClient.TryBuildUri(connection, "/", out _, out _));
        Assert.False(DeviceEndpoint.TryGetAddress(connection with { IpAddress = "192.168.1.2", PinnedAddress = "192.168.1.3" }, out _));
        Assert.True(DeviceEndpoint.TryGetAddress(connection with { IpAddress = "192.168.1.2" }, out _));
    }

    [Fact]
    public async Task ActualPinnedUdpConnectionUsesLiteralEndpoint()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var listener = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        var port = ((IPEndPoint)listener.Client.LocalEndPoint!).Port;
        var server = Task.Run(async () =>
        {
            var request = await listener.ReceiveAsync(timeout.Token);
            var packet = ZktecoSession.ParsePayload(request.Buffer);
            Assert.Equal((ushort)1000, packet.Command);
            // Independent known valid acknowledgement for initial reply zero.
            await listener.SendAsync(Convert.FromHexString("D007FBE534120000"), request.RemoteEndPoint, timeout.Token);
        }, timeout.Token);
        var connection = new DeviceConnection("nonexistent-reader.invalid", port, "udp", null, null, PinnedAddress: "127.0.0.1");
        await using (var session = await ZktecoSession.OpenAsync(connection, NullLogger.Instance, timeout.Token))
            await server;
    }

    [Fact]
    public async Task ActualPinnedHttpConnectionPreservesHost()
    {
        // No DNS, device, live service or database: single disposable loopback listener.
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var connection = new DeviceConnection("nonexistent-reader.invalid", port, "http", null, null, PinnedAddress: "127.0.0.1");
        var server = Task.Run(async () =>
        {
            using var socket = await listener.AcceptTcpClientAsync(timeout.Token);
            await using var stream = socket.GetStream();
            using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
            var headers = new List<string>();
            while (await reader.ReadLineAsync(timeout.Token) is { Length: > 0 } line) headers.Add(line);
            await stream.WriteAsync(Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Length: 2\r\nConnection: close\r\n\r\nOK"), timeout.Token);
            return headers;
        }, timeout.Token);
        using var transport = new BoundedDeviceHttpClient(NullLogger.Instance);
        Assert.True(BoundedDeviceHttpClient.TryBuildUri(connection, "/", out var uri, out _));
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        var response = await transport.SendAsync(connection, request, timeout.Token);
        Assert.Equal(HttpStatusCode.OK, response.Status);
        Assert.Equal("OK", response.Body);
        Assert.Contains(await server, x => x.Equals($"Host: nonexistent-reader.invalid:{port}", StringComparison.OrdinalIgnoreCase));
    }
}
