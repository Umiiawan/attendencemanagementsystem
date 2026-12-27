using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;
using AttendanceSystem.Application.DTOs.Devices;
using AttendanceSystem.DAL;
using AttendanceSystem.DAL.Drivers;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace AttendanceSystem.UnitTests.Hardware;

public sealed class ZktecoTcpTests
{
    private static readonly byte[] Session = [0x34, 0x12];

    [Fact]
    public async Task GetInfo_RejectsCorruptChecksum()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var server = Task.Run(async () =>
        {
            using var client = await listener.AcceptTcpClientAsync();
            await using var stream = client.GetStream();
            var request = await ReadRequestAsync(stream);
            var response = Response(2000, request, []);
            response[10] ^= 0x01;
            await stream.WriteAsync(response);
        });
        var result = await new ZKTecoDriver(NullLogger<ZKTecoDriver>.Instance).GetInfoAsync(Connection(port), default);
        result.Succeeded.Should().BeFalse();
        result.Code.Should().Be(DeviceErrorCode.InvalidResponse);
        await server;
    }

    [Fact]
    public async Task GetInfo_RejectsUnrelatedReplyIdentifier()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var server = Task.Run(async () =>
        {
            using var client = await listener.AcceptTcpClientAsync();
            await using var stream = client.GetStream();
            var request = await ReadRequestAsync(stream);
            await stream.WriteAsync(Response(2000, request with { ReplyId = 19 }, []));
        });
        var result = await new ZKTecoDriver(NullLogger<ZKTecoDriver>.Instance).GetInfoAsync(Connection(port), default);
        result.Succeeded.Should().BeFalse();
        result.Code.Should().Be(DeviceErrorCode.InvalidResponse);
        await server;
    }

    [Fact]
    public async Task GetInfo_RejectsTruncatedFramedResponse()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var server = Task.Run(async () =>
        {
            using var client = await listener.AcceptTcpClientAsync();
            await using var stream = client.GetStream();
            var request = await ReadRequestAsync(stream);
            var response = Response(2000, request, []);
            BinaryPrimitives.WriteUInt32LittleEndian(response.AsSpan(4), 32);
            await stream.WriteAsync(response);
        });
        var result = await new ZKTecoDriver(NullLogger<ZKTecoDriver>.Instance).GetInfoAsync(Connection(port), default);
        result.Succeeded.Should().BeFalse();
        result.Code.Should().Be(DeviceErrorCode.InvalidResponse);
        await server;
    }

    [Fact]
    public async Task GetInfo_RejectsOversizedFramedResponse()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var server = Task.Run(async () =>
        {
            using var client = await listener.AcceptTcpClientAsync();
            await using var stream = client.GetStream();
            await ReadRequestAsync(stream);
            var top = new byte[8];
            BinaryPrimitives.WriteUInt16LittleEndian(top, 20560);
            BinaryPrimitives.WriteUInt16LittleEndian(top.AsSpan(2), 32130);
            BinaryPrimitives.WriteUInt32LittleEndian(top.AsSpan(4), 16_777_217);
            await stream.WriteAsync(top);
        });
        var result = await new ZKTecoDriver(NullLogger<ZKTecoDriver>.Instance).GetInfoAsync(Connection(port), default);
        result.Succeeded.Should().BeFalse();
        result.Code.Should().Be(DeviceErrorCode.InvalidResponse);
        await server;
    }

    [Fact]
    public async Task GetInfo_ReadsDeviceNameSerialPlatformAndFirmware()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var server = ServeInfoAsync(listener, requireAuth: false);
        var driver = new ZKTecoDriver(NullLogger<ZKTecoDriver>.Instance);

        var result = await driver.GetInfoAsync(Connection(port), default);

        result.Succeeded.Should().BeTrue(result.Message);
        result.Info!.Manufacturer.Should().BeNull(); // Protocol is not physical OEM identity.
        result.Info.Model.Should().Be("ZEM560_TFT");
        result.Info.SerialNumber.Should().Be("SN-TEST-1");
        result.Info.FirmwareVersion.Should().Be("Ver 6.60");
        await server;
    }

    [Fact]
    public async Task H127PinnedHostnameUsesLiteralTcpEndpoint()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var server = ServeInfoAsync(listener, requireAuth: false);
        var result = await new ZKTecoDriver(NullLogger<ZKTecoDriver>.Instance)
            .GetInfoAsync(Connection(port) with { IpAddress = "nonexistent-reader.invalid", PinnedAddress = "127.0.0.1" }, timeout.Token);
        result.Succeeded.Should().BeTrue(result.Message);
        result.Info!.SerialNumber.Should().Be("SN-TEST-1");
        await server.WaitAsync(timeout.Token);
    }

    [Fact]
    public async Task GetInfo_WithCommunicationKey_PerformsAuthHandshake()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var server = ServeInfoAsync(listener, requireAuth: true);
        var driver = new ZKTecoDriver(NullLogger<ZKTecoDriver>.Instance);

        var result = await driver.GetInfoAsync(Connection(port, "123456"), default);

        result.Succeeded.Should().BeTrue(result.Message);
        await server;
    }

    [Fact]
    public async Task GetInfo_WithWrongCommunicationKey_ReportsAuthenticationFailure()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var server = Task.Run(async () =>
        {
            using var client = await listener.AcceptTcpClientAsync();
            await using var stream = client.GetStream();
            var connect = await ReadRequestAsync(stream);
            await stream.WriteAsync(Response(2005, connect, []));
            var auth = await ReadRequestAsync(stream);
            auth.Command.Should().Be(1102);
            await stream.WriteAsync(Response(2005, auth, []));
        });
        var driver = new ZKTecoDriver(NullLogger<ZKTecoDriver>.Instance);

        var result = await driver.GetInfoAsync(Connection(port, "999999"), default);

        result.Succeeded.Should().BeFalse();
        result.Code.Should().Be(DeviceErrorCode.AuthenticationFailed);
        await server;
    }

    [Fact]
    public async Task PullPunches_Parses16ByteRecords_AndFiltersSince()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var records = new[]
        {
            Record16(7, new DateTime(2026, 12, 8, 9, 0, 0), status: 1, punch: 2),
            Record16(42, new DateTime(2026, 12, 9, 10, 0, 0), status: 0, punch: 1)
        };
        var buffer = new byte[4 + records.Sum(x => x.Length)];
        BinaryPrimitives.WriteUInt32LittleEndian(buffer, (uint)records.Sum(x => x.Length));
        var offset = 4;
        foreach (var record in records) { record.CopyTo(buffer, offset); offset += record.Length; }
        var server = ServePullAsync(listener, buffer, 2);
        var driver = new ZKTecoDriver(NullLogger<ZKTecoDriver>.Instance);

        var result = await driver.PullPunchesAsync(Connection(port, timeZone: "Asia/Karachi"),
            new DateTimeOffset(2026, 12, 9, 0, 0, 0, TimeSpan.Zero), default);

        result.Succeeded.Should().BeTrue(result.Message);
        result.Punches.Should().ContainSingle();
        var punch = result.Punches[0];
        punch.EmployeeCode.Should().Be("42");
        punch.Direction.Should().Be("out");
        punch.VerificationType.Should().Be("password");
        punch.PunchTime.ToUniversalTime().Should().Be(new DateTimeOffset(2026, 12, 9, 5, 0, 0, TimeSpan.Zero));
        await server;
    }


    [Fact]
    public async Task PullPunches_Parses40ByteRecords_WithStringEmployeeCode()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var record = new byte[40];
        BinaryPrimitives.WriteUInt16LittleEndian(record, 9);
        Encoding.ASCII.GetBytes("EMP-77").CopyTo(record, 2);
        record[26] = 1;
        BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(27), EncodeTime(new DateTime(2026, 12, 9, 10, 0, 0)));
        record[31] = 2;
        var buffer = new byte[4 + record.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(buffer, (uint)record.Length);
        record.CopyTo(buffer, 4);
        var server = ServePullAsync(listener, buffer, 1);
        var driver = new ZKTecoDriver(NullLogger<ZKTecoDriver>.Instance);

        var result = await driver.PullPunchesAsync(Connection(port),
            new DateTimeOffset(2026, 12, 9, 0, 0, 0, TimeSpan.Zero), default);

        result.Succeeded.Should().BeTrue(result.Message);
        result.Punches.Should().ContainSingle();
        result.Punches[0].EmployeeCode.Should().Be("EMP-77");
        result.Punches[0].Direction.Should().Be("out");
        result.Punches[0].VerificationType.Should().Be("fingerprint");
        await server;
    }

    [Fact]
    public async Task PullPunches_ParsesMultiple40ByteRecords()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var records = new[]
        {
            Record40("EMP-77", new DateTime(2026, 12, 9, 10, 0, 0), status: 1, punch: 2),
            Record40("EMP-88", new DateTime(2026, 12, 9, 11, 0, 0), status: 0, punch: 1, uid: 10)
        };
        var buffer = BuildBuffer(records);
        var server = ServePullAsync(listener, buffer, 2);
        var driver = new ZKTecoDriver(NullLogger<ZKTecoDriver>.Instance);

        var result = await driver.PullPunchesAsync(Connection(port, timeZone: "Asia/Karachi"),
            new DateTimeOffset(2026, 12, 9, 0, 0, 0, TimeSpan.Zero), default);

        result.Succeeded.Should().BeTrue(result.Message);
        result.Punches.Should().HaveCount(2);
        result.Punches.Select(x => x.EmployeeCode).Should().BeEquivalentTo("EMP-77", "EMP-88");
        result.Punches.Should().Contain(x => x.EmployeeCode == "EMP-88" && x.Direction == "out" && x.VerificationType == "password");
        await server;
    }

    [Fact]
    public async Task PullPunches_RejectsInvalidTimestampsAndInvalidEmployeeCodes()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var invalidTime = Record40("BAD-TIME", new DateTime(2026, 12, 9, 10, 0, 0), 1, 2);
        BinaryPrimitives.WriteUInt32LittleEndian(invalidTime.AsSpan(27), uint.MaxValue);
        var invalidCode = Record40("   ", new DateTime(2026, 12, 9, 10, 5, 0), 1, 2, uid: 3);
        var valid = Record40("EMP-99", new DateTime(2026, 12, 9, 10, 10, 0), 0, 1, uid: 4);
        var buffer = BuildBuffer(new[] { invalidTime, invalidCode, valid });
        var server = ServePullAsync(listener, buffer, 3);
        var driver = new ZKTecoDriver(NullLogger<ZKTecoDriver>.Instance);

        var result = await driver.PullPunchesAsync(Connection(port),
            new DateTimeOffset(2026, 12, 9, 0, 0, 0, TimeSpan.Zero), default);

        result.Succeeded.Should().BeFalse();
        result.Code.Should().Be(DeviceErrorCode.InvalidResponse);
        result.Punches.Should().BeEmpty();
        await server;
    }

    [Fact]
    public async Task PullPunches_TruncatedBuffer_ReturnsInvalidResponse()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var record = Record40("EMP-77", new DateTime(2026, 12, 9, 10, 0, 0), 1, 2);
        var buffer = new byte[4 + 20];
        BinaryPrimitives.WriteUInt32LittleEndian(buffer, 40);
        record.AsSpan(0, 20).CopyTo(buffer.AsSpan(4));
        var server = ServePullAsync(listener, buffer, 1);
        var driver = new ZKTecoDriver(NullLogger<ZKTecoDriver>.Instance);

        var result = await driver.PullPunchesAsync(Connection(port),
            new DateTimeOffset(2026, 12, 9, 0, 0, 0, TimeSpan.Zero), default);

        result.Succeeded.Should().BeFalse();
        result.Code.Should().Be(DeviceErrorCode.InvalidResponse);
        result.Punches.Should().BeEmpty();
        await server;
    }

    [Fact]
    public async Task PullPunches_UnsupportedRecordSize_ReturnsIncompatibleFirmware()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var buffer = new byte[4 + 24];
        BinaryPrimitives.WriteUInt32LittleEndian(buffer, 24);
        var server = ServePullAsync(listener, buffer, 1);
        var driver = new ZKTecoDriver(NullLogger<ZKTecoDriver>.Instance);

        var result = await driver.PullPunchesAsync(Connection(port),
            new DateTimeOffset(2026, 12, 9, 0, 0, 0, TimeSpan.Zero), default);

        result.Succeeded.Should().BeFalse();
        result.Code.Should().Be(DeviceErrorCode.IncompatibleFirmware);
        result.Punches.Should().BeEmpty();
        await server;
    }

    [Fact]
    public async Task PullPunches_MalformedPacket_ReturnsInvalidResponse()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var server = Task.Run(async () =>
        {
            using var client = await listener.AcceptTcpClientAsync();
            await using var stream = client.GetStream();
            while (true)
            {
                var request = await ReadRequestAsync(stream);
                if (request.Command == 1000)
                {
                    await stream.WriteAsync(Response(2000, request, []));
                    continue;
                }
                if (request.Command == 50)
                {
                    await stream.WriteAsync(new byte[16]);
                    return;
                }
                return;
            }
        });
        var driver = new ZKTecoDriver(NullLogger<ZKTecoDriver>.Instance);

        var result = await driver.PullPunchesAsync(Connection(port, timeout: 1),
            new DateTimeOffset(2026, 12, 9, 0, 0, 0, TimeSpan.Zero), default);

        result.Succeeded.Should().BeFalse();
        result.Code.Should().Be(DeviceErrorCode.InvalidResponse);
        await server;
    }

    [Fact]
    public async Task PullPunches_Timeout_ReturnsExplicitTimeout()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var server = Task.Run(async () =>
        {
            try { using var client = await listener.AcceptTcpClientAsync(); await Task.Delay(3000); }
            catch { }
        });
        var driver = new ZKTecoDriver(NullLogger<ZKTecoDriver>.Instance);

        var result = await driver.PullPunchesAsync(Connection(port, timeout: 1), DateTimeOffset.UtcNow.AddDays(-1), default);

        result.Succeeded.Should().BeFalse();
        result.Code.Should().Be(DeviceErrorCode.Timeout);
        listener.Stop();
        await server;
    }

    internal static DeviceConnection Connection(int port, string? communicationKey = null, string? timeZone = "UTC", int timeout = 3)
        => new("127.0.0.1", port, "tcp", null, null, timeout, timeZone, communicationKey);

    internal static byte[] Record16(uint userId, DateTime time, byte status, byte punch)
    {
        var record = new byte[16];
        BinaryPrimitives.WriteUInt32LittleEndian(record, userId);
        BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(4), EncodeTime(time));
        record[8] = status;
        record[9] = punch;
        return record;
    }

    internal static byte[] Record40(string employeeCode, DateTime time, byte status, byte punch, uint uid = 9)
    {
        var record = new byte[40];
        BinaryPrimitives.WriteUInt16LittleEndian(record, (ushort)uid);
        Encoding.ASCII.GetBytes(employeeCode).CopyTo(record, 2);
        record[26] = status;
        BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(27), EncodeTime(time));
        record[31] = punch;
        return record;
    }

    internal static byte[] BuildBuffer(IReadOnlyList<byte[]> records)
    {
        var total = records.Sum(x => x.Length);
        var buffer = new byte[4 + total];
        BinaryPrimitives.WriteUInt32LittleEndian(buffer, (uint)total);
        var offset = 4;
        foreach (var record in records)
        {
            record.CopyTo(buffer, offset);
            offset += record.Length;
        }
        return buffer;
    }

    private static uint EncodeTime(DateTime time)
    {
        var days = (uint)(((time.Year % 100) * 12 * 31 + (time.Month - 1) * 31 + time.Day - 1) * 86400);
        return days + (uint)((time.Hour * 60 + time.Minute) * 60 + time.Second);
    }

    private static async Task ServeInfoAsync(TcpListener listener, bool requireAuth)
    {
        using var client = await listener.AcceptTcpClientAsync();
        await using var stream = client.GetStream();
        var authenticated = !requireAuth;
        while (true)
        {
            var request = await ReadRequestAsync(stream);
            switch (request.Command)
            {
                case 1000:
                    await stream.WriteAsync(Response(requireAuth ? (ushort)2005 : (ushort)2000, request, []));
                    break;
                case 1102:
                    authenticated = true;
                    await stream.WriteAsync(Response(2000, request, []));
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

    private static async Task ServePullAsync(TcpListener listener, byte[] buffer, int count)
    {
        using var client = await listener.AcceptTcpClientAsync();
        await using var stream = client.GetStream();
        while (true)
        {
            var request = await ReadRequestAsync(stream);
            switch (request.Command)
            {
                case 1000:
                    await stream.WriteAsync(Response(2000, request, []));
                    break;
                case 50:
                    var sizes = new byte[80];
                    BinaryPrimitives.WriteInt32LittleEndian(sizes.AsSpan(32), count);
                    await stream.WriteAsync(Response(2000, request, sizes));
                    break;
                case 1503:
                    var prepared = new byte[5];
                    BinaryPrimitives.WriteUInt32LittleEndian(prepared.AsSpan(1), (uint)buffer.Length);
                    await stream.WriteAsync(Response(1500, request, prepared));
                    break;
                case 1504:
                    await stream.WriteAsync(Response(2002, request, buffer));
                    await stream.WriteAsync(Response(2000, request, []));
                    break;
                case 1502:
                case 1001:
                    await stream.WriteAsync(Response(2000, request, []));
                    if (request.Command == 1001) return;
                    break;
                default:
                    await stream.WriteAsync(Response(2001, request, []));
                    break;
            }
        }
    }

    private static async Task<Request> ReadRequestAsync(NetworkStream stream)
    {
        var top = new byte[8];
        await ReadExactAsync(stream, top);
        var length = BinaryPrimitives.ReadUInt32LittleEndian(top.AsSpan(4));
        var body = new byte[(int)length];
        await ReadExactAsync(stream, body);
        return new Request(
            BinaryPrimitives.ReadUInt16LittleEndian(body),
            BinaryPrimitives.ReadUInt16LittleEndian(body.AsSpan(6)),
            body[8..]);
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

    private sealed record Request(ushort Command, ushort ReplyId, byte[] Data);
}
