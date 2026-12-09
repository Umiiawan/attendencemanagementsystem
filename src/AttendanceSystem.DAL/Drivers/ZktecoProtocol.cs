using System.Buffers.Binary;
using System.Net.Sockets;
using System.Text;
using AttendanceSystem.Application.DTOs.Devices;
using Microsoft.Extensions.Logging;

namespace AttendanceSystem.DAL.Drivers;

/// <summary>
/// Minimal read-only implementation of the public ZKTeco TCP/IP command set used by zkemkeeper/pyzk.
/// TCP framing is 8-byte top header (0x5050, 0x7282, payload length) + 8-byte command header + data.
/// Only connection, option/version reads, memory sizes and buffered attendance reads are implemented.
/// </summary>
internal sealed class ZktecoSession : IAsyncDisposable
{
    private const ushort Top1 = 20560, Top2 = 32130;
    private const ushort CmdConnect = 1000, CmdExit = 1001, CmdAuth = 1102, CmdOptionsRrq = 11,
        CmdGetVersion = 1100, CmdGetFreeSizes = 50, CmdAttlogRrq = 13, CmdPrepareBuffer = 1503,
        CmdReadBuffer = 1504, CmdFreeData = 1502;
    private const ushort AckOk = 2000, AckError = 2001, AckData = 2002, AckUnauth = 2005,
        PrepareData = 1500, Data = 1501, AckUnknown = 0xffff;
    private const int MaxBuffer = 16 * 1024 * 1024;

    private readonly TcpClient _client;
    private readonly NetworkStream _stream;
    private readonly int _timeoutSeconds;
    private readonly ILogger _logger;
    private ushort _session;
    private ushort _reply = 65534;

    private ZktecoSession(TcpClient client, NetworkStream stream, int timeoutSeconds, ILogger logger)
    {
        _client = client; _stream = stream; _timeoutSeconds = timeoutSeconds; _logger = logger;
    }

    public static async Task<ZktecoSession> OpenAsync(DeviceConnection connection, ILogger logger, CancellationToken ct)
    {
        if (!string.Equals(connection.Protocol, "tcp", StringComparison.OrdinalIgnoreCase))
            throw new ZktecoProtocolException(DeviceErrorCode.UnsupportedOperation, "ZKTeco supports TCP only; select tcp on port 4370.");
        if (connection.Port is < 1 or > 65535)
            throw new ZktecoProtocolException(DeviceErrorCode.InvalidCredentials, "Device port is invalid.");
        if (string.IsNullOrWhiteSpace(connection.IpAddress))
            throw new ZktecoProtocolException(DeviceErrorCode.InvalidCredentials, "Device address is missing.");

        var timeout = Math.Clamp(connection.TimeoutSeconds <= 0 ? 5 : connection.TimeoutSeconds, 1, 120);
        var client = new TcpClient { NoDelay = true };
        try
        {
            using var connectCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            connectCts.CancelAfter(TimeSpan.FromSeconds(timeout));
            await client.ConnectAsync(connection.IpAddress, connection.Port, connectCts.Token);
            var session = new ZktecoSession(client, client.GetStream(), timeout, logger);
            await session.AuthenticateAsync(connection, ct);
            return session;
        }
        catch (ZktecoProtocolException) { client.Dispose(); throw; }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            client.Dispose();
            throw new ZktecoProtocolException(DeviceErrorCode.Timeout, $"ZKTeco connection timed out after {timeout}s.");
        }
        catch (OperationCanceledException) { client.Dispose(); throw new ZktecoProtocolException(DeviceErrorCode.Canceled, "ZKTeco operation was canceled."); }
        catch (Exception ex) when (ex is SocketException or IOException)
        {
            client.Dispose();
            throw new ZktecoProtocolException(DeviceErrorCode.NetworkUnreachable, $"ZKTeco device is unreachable: {ex.Message}");
        }
    }

    private async Task AuthenticateAsync(DeviceConnection connection, CancellationToken ct)
    {
        var response = await SendRawAsync(CmdConnect, Array.Empty<byte>(), ct);
        _session = response.SessionId;
        if (response.Command == AckUnauth)
        {
            var key = MakeCommKey(connection.CommunicationKey, response.SessionId);
            if (key is null)
                throw new ZktecoProtocolException(DeviceErrorCode.AuthenticationFailed, "ZKTeco rejected the connection; set a valid numeric communication key.");
            response = await SendRawAsync(CmdAuth, key, ct);
            _session = response.SessionId == 0 ? _session : response.SessionId;
        }

        if (response.Command == AckUnauth)
            throw new ZktecoProtocolException(DeviceErrorCode.AuthenticationFailed, "ZKTeco communication-key authentication failed.");
        if (response.Command != AckOk)
            throw MapResponse(response.Command, "ZKTeco connection was rejected.");
        _session = response.SessionId == 0 ? _session : response.SessionId;
    }

    public async Task<string?> QueryOptionAsync(string name, CancellationToken ct)
    {
        var payload = Encoding.ASCII.GetBytes(name + "\0");
        var response = await SendCommandAsync(CmdOptionsRrq, payload, ct);
        if (response.Command != AckOk) return null;
        var text = Encoding.ASCII.GetString(response.Data).TrimEnd('\0');
        var equals = text.IndexOf('=');
        return equals >= 0 ? text[(equals + 1)..].Trim() : text.Trim();
    }

    public async Task<string?> GetVersionAsync(CancellationToken ct)
    {
        var response = await SendCommandAsync(CmdGetVersion, Array.Empty<byte>(), ct);
        return response.Command == AckOk ? Encoding.ASCII.GetString(response.Data).TrimEnd('\0').Trim() : null;
    }

    public async Task<int> GetAttendanceCountAsync(CancellationToken ct)
    {
        var response = await SendCommandAsync(CmdGetFreeSizes, Array.Empty<byte>(), ct);
        if (response.Command != AckOk || response.Data.Length < 80)
            throw new ZktecoProtocolException(DeviceErrorCode.IncompatibleFirmware, "ZKTeco did not return memory sizes.");
        var records = BinaryPrimitives.ReadInt32LittleEndian(response.Data.AsSpan(32, 4));
        return records < 0 ? 0 : records;
    }

    public async Task<byte[]> ReadAttendanceBufferAsync(CancellationToken ct)
    {
        try { return await ReadWithBufferAsync(CmdAttlogRrq, ct); }
        catch (ZktecoProtocolException ex) when (ex.Code is DeviceErrorCode.UnsupportedOperation or DeviceErrorCode.Rejected or DeviceErrorCode.IncompatibleFirmware)
        {
            _logger.LogWarning("ZKTeco buffered attendance read is unavailable: {Message}", ex.Message);
            throw new ZktecoProtocolException(DeviceErrorCode.IncompatibleFirmware,
                "This ZKTeco firmware does not support the buffered attendance-read command (1503/1504). Pull is disabled for this device; no records were fabricated.");
        }
    }

    private async Task<byte[]> ReadWithBufferAsync(ushort command, CancellationToken ct)
    {
        var request = new byte[11];
        request[0] = 1;
        BinaryPrimitives.WriteUInt16LittleEndian(request.AsSpan(1, 2), command);
        // bytes 3..10 are fct/ext, both zero.
        var response = await SendCommandAsync(CmdPrepareBuffer, request, ct);
        if (response.Command is AckData or Data) return response.Data;
        if (response.Command is not (PrepareData or AckOk))
            throw MapResponse(response.Command, "ZKTeco buffered attendance read was rejected.");

        var total = ReadBufferSize(response.Data);
        if (total <= 0 || total > MaxBuffer)
            throw new ZktecoProtocolException(DeviceErrorCode.InvalidResponse, "ZKTeco returned an invalid attendance buffer size.");

        var buffer = new byte[total];
        var offset = 0;
        while (offset < total)
        {
            var size = Math.Min(0xFFC0, total - offset);
            var chunkRequest = new byte[8];
            BinaryPrimitives.WriteInt32LittleEndian(chunkRequest.AsSpan(0, 4), offset);
            BinaryPrimitives.WriteInt32LittleEndian(chunkRequest.AsSpan(4, 4), size);
            var chunk = await SendCommandAsync(CmdReadBuffer, chunkRequest, ct);
            if (chunk.Command is not (AckData or Data))
                throw MapResponse(chunk.Command, "ZKTeco failed while reading the attendance buffer.");
            var take = Math.Min(size, chunk.Data.Length);
            Buffer.BlockCopy(chunk.Data, 0, buffer, offset, take);
            if (take < size)
                throw new ZktecoProtocolException(DeviceErrorCode.InvalidResponse, "ZKTeco attendance buffer ended early.");
            await ReadTrailingAckAsync(ct);
            offset += take;
        }

        try { await SendCommandAsync(CmdFreeData, Array.Empty<byte>(), ct); }
        catch (ZktecoProtocolException ex) { _logger.LogDebug("ZKTeco buffer release failed: {Message}", ex.Message); }
        return buffer;
    }

    private async Task ReadTrailingAckAsync(CancellationToken ct)
    {
        // The device follows a data packet with CMD_ACK_OK; some firmware omits it, so a short timeout is tolerated.
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(Math.Min(1, _timeoutSeconds)));
        try
        {
            var ack = await ReadPacketAsync(timeout.Token);
            if (ack.Command != AckOk)
                throw new ZktecoProtocolException(DeviceErrorCode.InvalidResponse, "ZKTeco did not acknowledge the attendance chunk.");
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
        catch (IOException) { }
        catch (SocketException) { }
    }

    private async Task<ZktecoPacket> SendCommandAsync(ushort command, byte[] data, CancellationToken ct)
    {
        if (_session == 0)
            throw new ZktecoProtocolException(DeviceErrorCode.AuthenticationFailed, "ZKTeco session is not authenticated.");
        return await SendRawAsync(command, data, ct);
    }

    private async Task<ZktecoPacket> SendRawAsync(ushort command, byte[] data, CancellationToken ct)
    {
        var packet = BuildPacket(command, data, _session, _reply);
        _reply = _reply == ushort.MaxValue ? (ushort)0 : (ushort)(_reply + 1);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(_timeoutSeconds));
        try
        {
            await _stream.WriteAsync(packet, timeout.Token);
            return await ReadPacketAsync(timeout.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new ZktecoProtocolException(DeviceErrorCode.Timeout, $"ZKTeco did not respond within {_timeoutSeconds}s.");
        }
        catch (OperationCanceledException) { throw new ZktecoProtocolException(DeviceErrorCode.Canceled, "ZKTeco operation was canceled."); }
        catch (Exception ex) when (ex is SocketException or IOException)
        {
            throw new ZktecoProtocolException(DeviceErrorCode.NetworkUnreachable, $"ZKTeco connection was lost: {ex.Message}");
        }
    }

    private async Task<ZktecoPacket> ReadPacketAsync(CancellationToken ct)
    {
        var top = await ReadExactAsync(8, ct);
        if (BinaryPrimitives.ReadUInt16LittleEndian(top) != Top1 || BinaryPrimitives.ReadUInt16LittleEndian(top.AsSpan(2)) != Top2)
            throw new ZktecoProtocolException(DeviceErrorCode.InvalidResponse, "ZKTeco response has an invalid TCP header.");
        var length = BinaryPrimitives.ReadUInt32LittleEndian(top.AsSpan(4));
        if (length < 8 || length > MaxBuffer)
            throw new ZktecoProtocolException(DeviceErrorCode.InvalidResponse, "ZKTeco response length is invalid.");
        var payload = await ReadExactAsync((int)length, ct);
        return new ZktecoPacket(
            BinaryPrimitives.ReadUInt16LittleEndian(payload),
            BinaryPrimitives.ReadUInt16LittleEndian(payload.AsSpan(4)),
            BinaryPrimitives.ReadUInt16LittleEndian(payload.AsSpan(6)),
            payload[8..]);
    }

    private async Task<byte[]> ReadExactAsync(int count, CancellationToken ct)
    {
        var buffer = new byte[count];
        var offset = 0;
        while (offset < count)
        {
            var read = await _stream.ReadAsync(buffer.AsMemory(offset, count - offset), ct);
            if (read == 0) throw new IOException("ZKTeco closed the connection.");
            offset += read;
        }
        return buffer;
    }

    private static int ReadBufferSize(byte[] data)
    {
        // pyzk reads the prepared-data length at [1..5]; some firmware puts it at [0..4].
        if (data.Length >= 5)
        {
            var atOne = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(1, 4));
            if (atOne is > 0 and <= MaxBuffer) return (int)atOne;
        }
        if (data.Length >= 4)
        {
            var atZero = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(0, 4));
            if (atZero is > 0 and <= MaxBuffer) return (int)atZero;
        }
        return 0;
    }

    private static ZktecoProtocolException MapResponse(ushort command, string fallback)
    {
        var (code, message) = command switch
        {
            AckError => (DeviceErrorCode.Rejected, "ZKTeco rejected the command."),
            AckUnauth => (DeviceErrorCode.AuthenticationFailed, "ZKTeco authentication failed."),
            AckUnknown or 0xfffd or 0xfffc or 0xfffb => (DeviceErrorCode.IncompatibleFirmware, "ZKTeco firmware does not support this command."),
            _ => (DeviceErrorCode.InvalidResponse, fallback)
        };
        return new ZktecoProtocolException(code, message);
    }

    public static byte[]? MakeCommKey(string? value, ushort session)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        if (!int.TryParse(value.Trim(), out var key)) return null;
        uint scrambled = 0;
        for (var i = 0; i < 32; i++) scrambled = (key & (1 << i)) != 0 ? (scrambled << 1) | 1 : scrambled << 1;
        scrambled += session;
        var bytes = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, scrambled);
        bytes[0] ^= (byte)'Z'; bytes[1] ^= (byte)'K'; bytes[2] ^= (byte)'S'; bytes[3] ^= (byte)'O';
        var word0 = BinaryPrimitives.ReadUInt16LittleEndian(bytes);
        var word1 = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(2));
        BinaryPrimitives.WriteUInt16LittleEndian(bytes, word1);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(2), word0);
        var ticks = (byte)50;
        bytes[0] ^= ticks; bytes[1] ^= ticks; bytes[2] = ticks; bytes[3] ^= ticks;
        return bytes;
    }

    public static ushort Checksum(ReadOnlySpan<byte> data)
    {
        var checksum = 0;
        var length = data.Length;
        var index = 0;
        while (length > 1)
        {
            checksum += data[index] | (data[index + 1] << 8);
            if (checksum > ushort.MaxValue) checksum -= ushort.MaxValue;
            index += 2; length -= 2;
        }
        if (length == 1) checksum += data[index];
        while (checksum > ushort.MaxValue) checksum -= ushort.MaxValue;
        checksum = ~checksum;
        while (checksum < 0) checksum += ushort.MaxValue;
        return (ushort)checksum;
    }

    private static byte[] BuildPacket(ushort command, byte[] data, ushort session, ushort reply)
    {
        var header = new byte[8];
        BinaryPrimitives.WriteUInt16LittleEndian(header, command);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(2), 0);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(4), session);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(6), reply);
        var body = new byte[8 + data.Length];
        header.CopyTo(body, 0);
        data.CopyTo(body, 8);
        BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(2), Checksum(body));
        var packet = new byte[8 + body.Length];
        BinaryPrimitives.WriteUInt16LittleEndian(packet, Top1);
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(2), Top2);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(4), (uint)body.Length);
        body.CopyTo(packet, 8);
        return packet;
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
            await SendCommandAsync(CmdExit, Array.Empty<byte>(), cts.Token);
        }
        catch { /* best-effort disconnect */ }
        finally
        {
            _stream.Dispose();
            _client.Dispose();
        }
    }
}

internal sealed record ZktecoPacket(ushort Command, ushort SessionId, ushort ReplyId, byte[] Data);

internal sealed class ZktecoProtocolException(DeviceErrorCode code, string message) : Exception(message)
{
    public DeviceErrorCode Code { get; } = code;
}
