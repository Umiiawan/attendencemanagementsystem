using System;
using System.Buffers.Binary;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using AttendanceSystem.Application.Common.Network;
using AttendanceSystem.Application.DeviceFingerprinting;
using AttendanceSystem.DAL;
using AttendanceSystem.DAL.Drivers;
using AttendanceSystem.Infrastructure.DeviceFingerprinting;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace AttendanceSystem.UnitTests.DeviceFingerprinting;

/// <summary>
/// Simulated transport/parser fixtures. These exercise the real ZKTeco TCP framing and the real
/// Hikvision HTTP/XML path through the identification providers. They are NOT physical hardware tests.
/// </summary>
public class ProtocolFixtureTests
{
    private static NetworkInterfaceInfo Interface() =>
        new("lo", "Loopback", OperationalStatus.Up, IPAddress.Parse("127.0.0.1"), 8, true, false);

    private static IDeviceDriverFactory Factory(string brand, IDeviceDriver driver)
    {
        var factory = new Mock<IDeviceDriverFactory>();
        factory.Setup(f => f.Create(brand)).Returns(driver);
        return factory.Object;
    }

    // ---------------------------------------------------------------- ZKTeco simulated server

    private sealed record Request(ushort Command, ushort ReplyId, byte[] Data);

    private static byte[] Response(ushort command, Request request, byte[] data)
    {
        var body = new byte[8 + data.Length];
        BinaryPrimitives.WriteUInt16LittleEndian(body, command);
        BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(4), 0x1234);
        BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(6), request.ReplyId);
        data.CopyTo(body, 8);
        BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(2), ZktecoSession.Checksum(body));
        var packet = new byte[8 + body.Length];
        BinaryPrimitives.WriteUInt16LittleEndian(packet, 20560);
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(2), 32130);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(4), (uint)body.Length);
        body.CopyTo(packet, 8);
        return packet;
    }

    private static async Task<Request> ReadRequestAsync(NetworkStream stream)
    {
        var top = new byte[8];
        await ReadExactAsync(stream, top);
        var length = BinaryPrimitives.ReadUInt32LittleEndian(top.AsSpan(4));
        var body = new byte[(int)length];
        await ReadExactAsync(stream, body);
        return new Request(BinaryPrimitives.ReadUInt16LittleEndian(body), BinaryPrimitives.ReadUInt16LittleEndian(body.AsSpan(6)), body[8..]);
    }

    private static async Task ReadExactAsync(NetworkStream stream, byte[] buffer)
    {
        var offset = 0;
        while (offset < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(offset));
            if (read == 0) throw new IOException("closed");
            offset += read;
        }
    }

    private static async Task ServeZktecoAsync(TcpListener listener, bool requireAuth, bool rejectAuth = false)
    {
        using var client = await listener.AcceptTcpClientAsync();
        await using var stream = client.GetStream();
        while (true)
        {
            Request request;
            try { request = await ReadRequestAsync(stream); }
            catch (IOException) { return; }
            switch (request.Command)
            {
                case 1000:
                    await stream.WriteAsync(Response(requireAuth ? (ushort)2005 : (ushort)2000, request, []));
                    break;
                case 1102:
                    await stream.WriteAsync(Response(rejectAuth ? (ushort)2005 : (ushort)2000, request, []));
                    break;
                case 11:
                    var key = Encoding.ASCII.GetString(request.Data).TrimEnd('\0');
                    var value = key switch
                    {
                        "~DeviceName" => "Reader One",
                        "~SerialNumber" => "SN-TEST-1",
                        "~Platform" => "ZEM560_TFT",
                        "~MAC" => "00:11:22:33:44:55",
                        _ => "unknown"
                    };
                    await stream.WriteAsync(Response(2000, request, Encoding.ASCII.GetBytes($"{key}={value}\0")));
                    break;
                case 1100:
                    await stream.WriteAsync(Response(2000, request, Encoding.ASCII.GetBytes("Ver 6.60\0")));
                    break;
                case 1001:
                    await stream.WriteAsync(Response(2000, request, []));
                    return;
                default:
                    await stream.WriteAsync(Response(2001, request, []));
                    break;
            }
        }
    }

    [Fact]
    public async Task Zkteco_ValidHandshake_IsVerifiedThroughRealTransport()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var server = ServeZktecoAsync(listener, requireAuth: false);
        var driver = new ZKTecoDriver(NullLogger<ZKTecoDriver>.Instance);
        var provider = new ZktecoIdentificationProvider(Factory("zkteco", driver));

        var result = await provider.IdentifyAsync(IPAddress.Loopback, port, Interface(), CancellationToken.None);

        Assert.True(result.Verified);
        Assert.Null(result.Manufacturer);
        Assert.Equal("SN-TEST-1", result.SerialNumber);
        await server;
    }

    [Fact]
    public async Task Zkteco_AuthenticationRequired_IsReportedWithoutGuessingKey()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var server = ServeZktecoAsync(listener, requireAuth: true);
        var driver = new ZKTecoDriver(NullLogger<ZKTecoDriver>.Instance);
        var provider = new ZktecoIdentificationProvider(Factory("zkteco", driver));

        var result = await provider.IdentifyAsync(IPAddress.Loopback, port, Interface(), CancellationToken.None);

        Assert.False(result.Verified);
        Assert.NotNull(result.AuthenticationRequirement);
        await server;
    }

    [Fact]
    public async Task Zkteco_OrdinaryTcpServerOnPort4370_IsNotVerified()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var server = Task.Run(async () =>
        {
            using var client = await listener.AcceptTcpClientAsync();
            await using var stream = client.GetStream();
            var request = await ReadRequestAsync(stream);
            // Well-framed but unrecognized command: an ordinary TCP service, not ZKTeco.
            await stream.WriteAsync(Response(9999, request, []));
        });
        var driver = new ZKTecoDriver(NullLogger<ZKTecoDriver>.Instance);
        var provider = new ZktecoIdentificationProvider(Factory("zkteco", driver));

        var result = await provider.IdentifyAsync(IPAddress.Loopback, port, Interface(), CancellationToken.None);

        Assert.False(result.Verified);
        await server;
    }

    // ---------------------------------------------------------------- Hikvision simulated HTTP server

    private static async Task ServeHttpAsync(TcpListener listener, string response)
    {
        using var client = await listener.AcceptTcpClientAsync();
        await using var stream = client.GetStream();
        var buffer = new byte[4096];
        await stream.ReadAsync(buffer); // consume request
        await stream.WriteAsync(Encoding.UTF8.GetBytes(response));
    }

    private static async Task<(int Port, Task Server)> StartHikvisionAsync(string statusLineAndBody, bool close = true)
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var server = ServeHttpAsync(listener, statusLineAndBody);
        return (port, server);
    }

    private static string HttpOk(string body) =>
        $"HTTP/1.1 200 OK\r\nContent-Type: application/xml\r\nContent-Length: {Encoding.UTF8.GetByteCount(body)}\r\nConnection: close\r\n\r\n{body}";

    private static string HttpStatus(int code, string body) =>
        $"HTTP/1.1 {code} {code}\r\nContent-Type: application/xml\r\nContent-Length: {Encoding.UTF8.GetByteCount(body)}\r\nConnection: close\r\n\r\n{body}";

    private static HikvisionIdentificationProvider HikvisionProvider()
        => new(Factory("hikvision", new AttendanceSystem.DAL.Drivers.HikvisionDriver(NullLogger<AttendanceSystem.DAL.Drivers.HikvisionDriver>.Instance)));

    [Fact]
    public async Task Hikvision_ValidIsapiResponse_IsVerifiedThroughRealHttp()
    {
        const string body = """
            <?xml version="1.0" encoding="UTF-8"?>
            <DeviceInfo xmlns="http://www.hikvision.com/ver20/XMLSchema">
              <deviceName>Door</deviceName>
              <model>DS-K1T</model>
              <serialNumber>SN-HIK-1</serialNumber>
              <firmwareVersion>V5.0</firmwareVersion>
              <manufacturer>Hikvision</manufacturer>
            </DeviceInfo>
            """;
        var (port, server) = await StartHikvisionAsync(HttpOk(body));

        var result = await HikvisionProvider().IdentifyAsync(IPAddress.Loopback, port, Interface(), CancellationToken.None);

        Assert.True(result.Verified);
        Assert.Equal("DS-K1T", result.Model);
        await server;
    }

    [Fact]
    public async Task HikvisionCamera_IsNotAttendanceCapable()
    {
        const string body = "<DeviceInfo xmlns='http://www.hikvision.com/ver20/XMLSchema'><model>DS-2CD2143</model><serialNumber>CAM-1</serialNumber><deviceType>IPC</deviceType></DeviceInfo>";
        var (port, server) = await StartHikvisionAsync(HttpOk(body));
        var result = await HikvisionProvider().IdentifyAsync(IPAddress.Loopback, port, Interface(), CancellationToken.None);
        Assert.True(result.Verified);
        Assert.DoesNotContain("attendance-retrieval:adapter-supported", result.Capabilities);
        await server;
    }

    [Fact]
    public async Task Hikvision_GenericHttpXml_IsNotVerified()
    {
        var (port, server) = await StartHikvisionAsync(HttpOk("<root><hello>world</hello></root>"));

        var result = await HikvisionProvider().IdentifyAsync(IPAddress.Loopback, port, Interface(), CancellationToken.None);

        Assert.False(result.Verified);
        await server;
    }

    [Fact]
    public async Task Hikvision_Unauthorized_ReportsAuthenticationRequirement()
    {
        var (port, server) = await StartHikvisionAsync(HttpStatus(401, "<root/>"));

        var result = await HikvisionProvider().IdentifyAsync(IPAddress.Loopback, port, Interface(), CancellationToken.None);

        Assert.False(result.Verified);
        Assert.NotNull(result.AuthenticationRequirement);
        await server;
    }

    [Fact]
    public async Task Hikvision_MalformedXml_IsNotVerified()
    {
        var (port, server) = await StartHikvisionAsync(HttpOk("<not-closed>"));

        var result = await HikvisionProvider().IdentifyAsync(IPAddress.Loopback, port, Interface(), CancellationToken.None);

        Assert.False(result.Verified);
        await server;
    }

    [Fact]
    public async Task Hikvision_XxeIsRejected()
    {
        const string body = """
            <?xml version="1.0"?>
            <!DOCTYPE root [<!ENTITY xxe SYSTEM "file:///etc/passwd">]>
            <root>&xxe;</root>
            """;
        var (port, server) = await StartHikvisionAsync(HttpOk(body));

        var result = await HikvisionProvider().IdentifyAsync(IPAddress.Loopback, port, Interface(), CancellationToken.None);

        Assert.False(result.Verified);
        await server;
    }

    [Fact]
    public async Task Hikvision_RedirectIsNotFollowed()
    {
        const string redirect = "HTTP/1.1 302 Found\r\nLocation: http://127.0.0.1:1/other\r\nContent-Length: 0\r\nConnection: close\r\n\r\n";
        var (port, server) = await StartHikvisionAsync(redirect);

        var result = await HikvisionProvider().IdentifyAsync(IPAddress.Loopback, port, Interface(), CancellationToken.None);

        Assert.False(result.Verified);
        await server;
    }

    [Fact]
    public async Task Hikvision_Timeout_IsNotVerified()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var server = Task.Run(async () =>
        {
            try { using var client = await listener.AcceptTcpClientAsync(); await Task.Delay(6000); }
            catch { }
        });

        var result = await HikvisionProvider().IdentifyAsync(IPAddress.Loopback, port, Interface(), CancellationToken.None);

        Assert.False(result.Verified);
        listener.Stop();
        await server;
    }

    // ---------------------------------------------------------------- authentication verification

    [Fact]
    public async Task Zkteco_Authenticate_WithValidCommunicationKey_Succeeds()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var server = ServeZktecoAsync(listener, requireAuth: true);
        var provider = new ZktecoIdentificationProvider(Factory("zkteco", new ZKTecoDriver(NullLogger<ZKTecoDriver>.Instance)));

        var outcome = await provider.AuthenticateAsync(IPAddress.Loopback, port, Interface(),
            new AttendanceSystem.Application.DeviceFingerprinting.DeviceAuthenticationCredentials(null, null, "123456"), CancellationToken.None);

        Assert.True(outcome.Succeeded);
        await server;
    }

    [Fact]
    public async Task Zkteco_Authenticate_WithRejectedKey_FailsWithoutGuessing()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var server = ServeZktecoAsync(listener, requireAuth: true, rejectAuth: true);
        var provider = new ZktecoIdentificationProvider(Factory("zkteco", new ZKTecoDriver(NullLogger<ZKTecoDriver>.Instance)));

        var outcome = await provider.AuthenticateAsync(IPAddress.Loopback, port, Interface(),
            new AttendanceSystem.Application.DeviceFingerprinting.DeviceAuthenticationCredentials(null, null, "000000"), CancellationToken.None);

        Assert.False(outcome.Succeeded);
        Assert.NotNull(outcome.AuthenticationRequirement);
        await server;
    }

    [Fact]
    public async Task Hikvision_Authenticate_BasicCredentials_VerifiedThroughRealHttp()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var server = ServeHikvisionWithBasicAuthAsync(listener, "secret");
        var provider = HikvisionProvider();

        var outcome = await provider.AuthenticateAsync(IPAddress.Loopback, port, Interface(),
            new AttendanceSystem.Application.DeviceFingerprinting.DeviceAuthenticationCredentials("admin", "secret", null), CancellationToken.None);

        Assert.True(outcome.Succeeded);
        listener.Stop();
        await server;
    }

    [Fact]
    public async Task Hikvision_Authenticate_RejectedCredentials_Fails()
    {
        var (port, server) = await StartHikvisionAsync(HttpStatus(401, "<root/>"));
        var provider = HikvisionProvider();

        var outcome = await provider.AuthenticateAsync(IPAddress.Loopback, port, Interface(),
            new AttendanceSystem.Application.DeviceFingerprinting.DeviceAuthenticationCredentials("admin", "wrong", null), CancellationToken.None);

        Assert.False(outcome.Succeeded);
        Assert.NotNull(outcome.AuthenticationRequirement);
        await server;
    }

    private static async Task ServeHikvisionWithBasicAuthAsync(TcpListener listener, string expectedPassword)
    {
        try
        {
            while (true)
            {
                using var client = await listener.AcceptTcpClientAsync();
                await using var stream = client.GetStream();
                var buffer = new byte[8192];
                var read = await stream.ReadAsync(buffer);
                var request = Encoding.UTF8.GetString(buffer, 0, read);
                var authorization = request.Split("\r\n")
                    .FirstOrDefault(line => line.StartsWith("Authorization:", StringComparison.OrdinalIgnoreCase));

                var accepted = false;
                if (authorization is not null)
                {
                    var value = authorization[(authorization.IndexOf(':') + 1)..].Trim();
                    if (value.StartsWith("Basic ", StringComparison.OrdinalIgnoreCase))
                    {
                        try
                        {
                            var decoded = Encoding.UTF8.GetString(Convert.FromBase64String(value[6..].Trim()));
                            var colon = decoded.IndexOf(':');
                            accepted = colon >= 0 && decoded[(colon + 1)..] == expectedPassword;
                        }
                        catch (FormatException) { }
                    }
                }

                if (accepted)
                {
                    const string body = """
                        <?xml version="1.0" encoding="UTF-8"?>
                        <DeviceInfo xmlns="http://www.hikvision.com/ver20/XMLSchema">
                          <model>DS-K1T</model><serialNumber>SN-HIK-1</serialNumber><firmwareVersion>V5.0</firmwareVersion>
                        </DeviceInfo>
                        """;
                    await stream.WriteAsync(Encoding.UTF8.GetBytes(HttpOk(body)));
                }
                else
                {
                    await stream.WriteAsync(Encoding.UTF8.GetBytes(
                        "HTTP/1.1 401 Unauthorized\r\nWWW-Authenticate: Basic realm=\"test\"\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"));
                }
                await stream.FlushAsync();
            }
        }
        catch (Exception exception) when (exception is SocketException or ObjectDisposedException or IOException)
        {
            // listener stopped at the end of the test
        }
    }
}
