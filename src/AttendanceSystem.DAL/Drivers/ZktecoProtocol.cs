using System.Buffers.Binary;
using System.Net.Sockets;
using System.Net;
using System.Text;
using AttendanceSystem.Application.DTOs.Devices;
using Microsoft.Extensions.Logging;

namespace AttendanceSystem.DAL.Drivers;

/// <summary>
/// Minimal read-only implementation of the public ZKTeco TCP/IP command set used by zkemkeeper/pyzk.
/// TCP framing is 8-byte top header (0x5050, 0x7d82, payload length) + 8-byte command header + data.
/// Only connection, option/version reads, memory sizes and TCP buffered attendance reads are implemented. UDP is diagnostic-only.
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

    private readonly TcpClient? _client;
    private readonly NetworkStream? _stream;
    private readonly UdpClient? _udp;
    private readonly int _timeoutSeconds;
    private readonly ILogger _logger;
    private ushort _session;
    private ushort _reply = 65534;

    private ZktecoSession(TcpClient? client, NetworkStream? stream, UdpClient? udp, int timeoutSeconds, ILogger logger)
    {
        _client = client; _stream = stream; _udp = udp; _timeoutSeconds = timeoutSeconds; _logger = logger;
    }

    public static async Task<ZktecoSession> OpenAsync(DeviceConnection connection, ILogger logger, CancellationToken ct)
    {
        var udp = string.Equals(connection.Protocol, "udp", StringComparison.OrdinalIgnoreCase);
        if (!udp && !string.Equals(connection.Protocol, "tcp", StringComparison.OrdinalIgnoreCase))
            throw new ZktecoProtocolException(DeviceErrorCode.UnsupportedOperation, "Unsupported ZKTeco transport; select TCP or explicit UDP diagnostics.");
        if (connection.Port is < 1 or > 65535)
            throw new ZktecoProtocolException(DeviceErrorCode.InvalidCredentials, "Device port is invalid.");
        if (string.IsNullOrWhiteSpace(connection.IpAddress))
            throw new ZktecoProtocolException(DeviceErrorCode.InvalidCredentials, "Device address is missing.");

        var timeout = Math.Clamp(connection.TimeoutSeconds <= 0 ? 5 : connection.TimeoutSeconds, 1, 120);
        if (connection.SourceAddress is not null &&
            (!IPAddress.TryParse(connection.SourceAddress, out var parsedSource) || parsedSource.AddressFamily != AddressFamily.InterNetwork))
            throw new ZktecoProtocolException(DeviceErrorCode.InvalidCredentials, "Selected network source address is invalid.");
        TcpClient? client = null;
        UdpClient? datagram = null;
        try
        {
            using var connectCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            connectCts.CancelAfter(TimeSpan.FromSeconds(timeout));
            ZktecoSession session;
            if (udp)
            {
                // UDP verification is explicit, unicast and restricted to the selected peer.
                if (!IPAddress.TryParse(connection.IpAddress, out var peer) || peer.AddressFamily != AddressFamily.InterNetwork)
                    throw new ZktecoProtocolException(DeviceErrorCode.InvalidCredentials, "UDP diagnostics require an IPv4 address.");
                datagram = new UdpClient(new IPEndPoint(connection.SourceAddress is null ? IPAddress.Any : IPAddress.Parse(connection.SourceAddress), 0));
                datagram.Connect(peer, connection.Port);
                session = new ZktecoSession(null, null, datagram, timeout, logger);
            }
            else
            {
                client = connection.SourceAddress is null ? new TcpClient() : new TcpClient(new IPEndPoint(IPAddress.Parse(connection.SourceAddress), 0));
                client.NoDelay = true;
                await client.ConnectAsync(connection.IpAddress, connection.Port, connectCts.Token);
                session = new ZktecoSession(client, client.GetStream(), null, timeout, logger);
            }
            await session.AuthenticateAsync(connection, ct);
            return session;
        }
        catch (ZktecoProtocolException) { client?.Dispose(); datagram?.Dispose(); throw; }
        catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
        {
            client?.Dispose(); datagram?.Dispose();
            throw new ZktecoProtocolException(DeviceErrorCode.Timeout, $"TCP transport connection timed out after {timeout}s.", ex);
        }
        catch (OperationCanceledException ex) { client?.Dispose(); datagram?.Dispose(); throw new ZktecoProtocolException(DeviceErrorCode.Canceled, "ZKTeco operation was canceled.", ex); }
        catch (Exception ex) when (ex is SocketException or IOException)
        {
            client?.Dispose(); datagram?.Dispose();
            throw new ZktecoProtocolException(DeviceErrorCode.NetworkUnreachable, "ZKTeco transport connection failed.", ex);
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
        if (_session == 0) throw new ZktecoProtocolException(DeviceErrorCode.InvalidResponse, "ZKTeco returned an invalid zero session identifier.");
    }

    public async Task<string?> QueryOptionAsync(string name, CancellationToken ct)
    {
        var payload = Encoding.ASCII.GetBytes(name + "\0");
        var response = await SendCommandAsync(CmdOptionsRrq, payload, ct);
        if (response.Command == AckUnauth) throw MapResponse(response.Command, "Authentication failed.");
        if (response.Command is not (AckOk or AckData or Data)) return null;
        var text = Encoding.ASCII.GetString(response.Data).TrimEnd('\0');
        var equals = text.IndexOf('=');
        return equals >= 0 ? text[(equals + 1)..].Trim() : text.Trim();
    }

    public async Task<string?> GetVersionAsync(CancellationToken ct)
    {
        var response = await SendCommandAsync(CmdGetVersion, Array.Empty<byte>(), ct);
        if (response.Command == AckUnauth) throw MapResponse(response.Command, "Authentication failed.");
        return response.Command is AckOk or AckData or Data ? Encoding.ASCII.GetString(response.Data).TrimEnd('\0').Trim() : null;
    }

    public async Task<int> GetAttendanceCountAsync(CancellationToken ct)
    {
        var response = await SendCommandAsync(CmdGetFreeSizes, Array.Empty<byte>(), ct);
        if (response.Command != AckOk || response.Data.Length < 80)
            throw new ZktecoProtocolException(DeviceErrorCode.IncompatibleFirmware, "ZKTeco did not return memory sizes.");
        var records = BinaryPrimitives.ReadInt32LittleEndian(response.Data.AsSpan(32, 4));
        if (records < 0) throw new ZktecoProtocolException(DeviceErrorCode.InvalidResponse, "Invalid negative attendance count.");
        return records;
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

        var total = ReadBufferSize(response.Command, response.Data);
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
            if (chunk.Command == PrepareData)
                await ReadPreparedChunkAsync(chunk, buffer, offset, size, ct);
            else if (chunk.Command is AckData or Data)
            {
                if (chunk.Data.Length != size)
                    throw new ZktecoProtocolException(DeviceErrorCode.InvalidResponse, "ZKTeco inline attendance chunk length differs from request.");
                chunk.Data.CopyTo(buffer, offset);
                // Legacy ACK_DATA responses include an acknowledgement; documented CMD_DATA is inline.
                if (chunk.Command == AckData) await ReadChunkAckAsync(ct);
            }
            else throw MapResponse(chunk.Command, "ZKTeco failed while reading the attendance buffer.");
            offset += size;
        }

        try { await SendCommandAsync(CmdFreeData, Array.Empty<byte>(), ct); }
        catch (ZktecoProtocolException ex) { _logger.LogDebug("ZKTeco buffer release failed: {Message}", ex.Message); }
        return buffer;
    }

    private async Task ReadPreparedChunkAsync(ZktecoPacket prepared, byte[] buffer, int offset, int size, CancellationToken ct)
    {
        if (prepared.Data.Length < 4 || BinaryPrimitives.ReadUInt32LittleEndian(prepared.Data) != (uint)size)
            throw new ZktecoProtocolException(DeviceErrorCode.InvalidResponse, "ZKTeco prepared chunk length differs from request.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(_timeoutSeconds));
        try
        {
            await AssemblePreparedChunkAsync(buffer, offset, size, _session, _reply, ReadPacketAsync, timeout.Token);
        }
        catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
        { throw new ZktecoProtocolException(DeviceErrorCode.Timeout, "ZKTeco attendance transfer timed out.", ex); }
        catch (Exception ex) when (ex is IOException or SocketException)
        { throw new ZktecoProtocolException(DeviceErrorCode.NetworkUnreachable, "ZKTeco attendance transfer interrupted.", ex); }
    }

    internal static async Task AssemblePreparedChunkAsync(byte[] buffer, int offset, int size, ushort session, ushort reply,
        Func<CancellationToken, Task<ZktecoPacket>> read, CancellationToken ct)
    {
        var received = 0;
        ushort sequence = 0;
        while (received < size)
        {
            var packet = await read(ct);
            if (packet.Command != Data || packet.SessionId != sequence++ || packet.ReplyId != reply ||
                packet.Data.Length == 0 || packet.Data.Length > size - received)
                throw new ZktecoProtocolException(DeviceErrorCode.InvalidResponse, "Invalid ZKTeco attendance transfer packet.");
            packet.Data.CopyTo(buffer, offset + received);
            received += packet.Data.Length;
        }
        var ack = await read(ct);
        if (ack.Command != AckOk || ack.SessionId != session || ack.ReplyId != reply)
            throw new ZktecoProtocolException(DeviceErrorCode.InvalidResponse, "ZKTeco did not acknowledge the attendance chunk.");
    }

    private async Task ReadChunkAckAsync(CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(_timeoutSeconds));
        try { await ValidateChunkAckAsync(timeout.Token); }
        catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
        { throw new ZktecoProtocolException(DeviceErrorCode.Timeout, "ZKTeco attendance acknowledgement timed out.", ex); }
        catch (Exception ex) when (ex is IOException or SocketException)
        { throw new ZktecoProtocolException(DeviceErrorCode.NetworkUnreachable, "ZKTeco attendance acknowledgement interrupted.", ex); }
    }

    private async Task ValidateChunkAckAsync(CancellationToken ct)
    {
        var ack = await ReadPacketAsync(ct);
        if (ack.Command != AckOk || ack.SessionId != _session || ack.ReplyId != _reply)
            throw new ZktecoProtocolException(DeviceErrorCode.InvalidResponse, "ZKTeco did not acknowledge the attendance chunk.");
    }

    private async Task<ZktecoPacket> SendCommandAsync(ushort command, byte[] data, CancellationToken ct)
    {
        if (_session == 0)
            throw new ZktecoProtocolException(DeviceErrorCode.AuthenticationFailed, "ZKTeco session is not authenticated.");
        return await SendRawAsync(command, data, ct);
    }

    private async Task<ZktecoPacket> SendRawAsync(ushort command, byte[] data, CancellationToken ct)
    {
        var packet = BuildPacket(command, data, _session, _reply, _udp is null);
        var expectedReply = NextReply(_reply);
        _reply = expectedReply;
        var stage = command == CmdConnect ? "handshake" : command == CmdAuth ? "authentication" : "read-only command";
        var transport = _udp is null ? "TCP" : "UDP";
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(_timeoutSeconds));
        try
        {
            if (_udp is not null) await _udp.SendAsync(packet.AsMemory(), timeout.Token);
            else await _stream!.WriteAsync(packet, timeout.Token);
            var response = await ReadPacketAsync(timeout.Token);
            if (response.ReplyId != expectedReply || (command != CmdConnect && response.SessionId != _session))
                throw new ZktecoProtocolException(DeviceErrorCode.InvalidResponse, "ZKTeco response does not match the command session or reply identifier.");
            return response;
        }
        catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
        {
            throw new ZktecoProtocolException(DeviceErrorCode.Timeout, $"ZKTeco {transport} {stage} timed out after {_timeoutSeconds}s.", ex);
        }
        catch (OperationCanceledException) { throw new ZktecoProtocolException(DeviceErrorCode.Canceled, "ZKTeco operation was canceled."); }
        catch (Exception ex) when (ex is SocketException or IOException)
        {
            throw new ZktecoProtocolException(DeviceErrorCode.NetworkUnreachable, $"ZKTeco {transport} transport failed during {stage}.", ex);
        }
    }

    private async Task<ZktecoPacket> ReadPacketAsync(CancellationToken ct)
    {
        if (_udp is not null)
            return ParsePayload((await _udp.ReceiveAsync(ct)).Buffer);
        var top = await ReadExactAsync(8, ct);
        if (BinaryPrimitives.ReadUInt16LittleEndian(top) == Top1 && BinaryPrimitives.ReadUInt16LittleEndian(top.AsSpan(2)) == 0x7c83)
            throw new ZktecoProtocolException(DeviceErrorCode.IncompatibleFirmware, "ZKTeco returned an encrypted protocol frame; this legacy adapter does not support it.");
        if (BinaryPrimitives.ReadUInt16LittleEndian(top) != Top1 || BinaryPrimitives.ReadUInt16LittleEndian(top.AsSpan(2)) != Top2)
            throw new ZktecoProtocolException(DeviceErrorCode.InvalidResponse, "ZKTeco response has an invalid TCP header.");
        var length = BinaryPrimitives.ReadUInt32LittleEndian(top.AsSpan(4));
        if (length < 8 || length > MaxBuffer)
            throw new ZktecoProtocolException(DeviceErrorCode.InvalidResponse, "ZKTeco response length is invalid.");
        return ParsePayload(await ReadExactAsync((int)length, ct));
    }

    internal static ZktecoPacket ParsePayload(byte[] payload)
    {
        if (payload.Length < 8 || payload.Length > MaxBuffer)
            throw new ZktecoProtocolException(DeviceErrorCode.InvalidResponse, "ZKTeco response length is invalid.");
        var receivedChecksum = BinaryPrimitives.ReadUInt16LittleEndian(payload.AsSpan(2));
        var copy = payload.ToArray();
        BinaryPrimitives.WriteUInt16LittleEndian(copy.AsSpan(2), 0);
        if (receivedChecksum != Checksum(copy))
            throw new ZktecoProtocolException(DeviceErrorCode.InvalidResponse, "ZKTeco response checksum is invalid.");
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
            var read = await _stream!.ReadAsync(buffer.AsMemory(offset, count - offset), ct);
            if (read == 0) throw new ZktecoProtocolException(DeviceErrorCode.InvalidResponse, "ZKTeco response ended before its declared length.");
            offset += read;
        }
        return buffer;
    }

    private static int ReadBufferSize(ushort command, byte[] data)
    {
        // Buffered-read ACK_OK has a one-byte discriminator before the size.
        // Legacy PREPARE_DATA has a 4-byte size (or the 5-byte discriminator form).
        var offset = command == AckOk || data.Length == 5 ? 1 : 0;
        if (data.Length < offset + 4) return 0;
        var size = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(offset, 4));
        return size <= MaxBuffer ? (int)size : 0;
    }

    private static ZktecoProtocolException MapResponse(ushort command, string fallback)
    {
        var (code, message) = command switch
        {
            AckError => (DeviceErrorCode.Rejected, "ZKTeco rejected the command."),
            AckUnauth => (DeviceErrorCode.AuthenticationFailed, "ZKTeco authentication failed."),
            6001 => (DeviceErrorCode.IncompatibleFirmware, "ZKTeco requested an encrypted handshake; this legacy adapter does not support it."),
            AckUnknown or 0xfffd or 0xfffc or 0xfffb => (DeviceErrorCode.IncompatibleFirmware, "ZKTeco firmware does not support this command."),
            _ => (DeviceErrorCode.InvalidResponse, fallback)
        };
        return new ZktecoProtocolException(code, message);
    }

    public static byte[]? MakeCommKey(string? value, ushort session)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        if (!int.TryParse(value.Trim(), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var key) || key < 0) return null;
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
        // Standard one's complement of the end-around-carry sum of the actual wire words.
        return (ushort)(ushort.MaxValue - checksum);
    }

    internal static ushort NextReply(ushort reply) => reply >= 65534 ? (ushort)0 : (ushort)(reply + 1);

    internal static byte[] BuildPacket(ushort command, byte[] data, ushort session, ushort reply, bool tcp = true)
    {
        var header = new byte[8];
        BinaryPrimitives.WriteUInt16LittleEndian(header, command);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(2), 0);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(4), session);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(6), reply);
        var body = new byte[8 + data.Length];
        header.CopyTo(body, 0);
        data.CopyTo(body, 8);
        // Increment first, then checksum the transmitted bytes. This matches the legacy
        // pyzk previous-counter checksum construction without its off-by-one receive validation.
        BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(6), NextReply(reply));
        BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(2), Checksum(body));
        if (!tcp) return body;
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
            _stream?.Dispose();
            _client?.Dispose();
            _udp?.Dispose();
        }
    }
}

internal sealed record ZktecoPacket(ushort Command, ushort SessionId, ushort ReplyId, byte[] Data);

internal sealed class ZktecoProtocolException(DeviceErrorCode code, string message, Exception? inner = null) : Exception(message, inner)
{
    public DeviceErrorCode Code { get; } = code;
}
