using System.Buffers.Binary;
using System.Text;
using AttendanceSystem.Application.DTOs.Devices;
using Microsoft.Extensions.Logging;

namespace AttendanceSystem.DAL.Drivers;

/// <summary>
/// Read-only ZKTeco TCP/IP (port 4370) attendance pull. Uses the public command set implemented by
/// zkemkeeper/pyzk; no vendor SDK or proprietary binary is redistributed. Employee/card/door writes and
/// access-control events are reported as unsupported rather than simulated.
/// </summary>
public sealed class ZKTecoDriver(ILogger<ZKTecoDriver> logger) : IDeviceDriver
{
    public string Brand => "zkteco";
    public bool SupportsCredentialEnrollment => false;
    public DeviceCapability Capabilities =>
        DeviceCapability.ConnectionTest | DeviceCapability.DeviceInfo |
        DeviceCapability.AttendanceEvents | DeviceCapability.Health;

    public async Task<DeviceConnectionCheck> TestConnectionAsync(DeviceConnection connection, CancellationToken cancellationToken)
    {
        var info = await GetInfoAsync(connection, cancellationToken);
        return new DeviceConnectionCheck(info.Succeeded, info.Message, null, info.Code);
    }

    public async Task<DeviceInfoResult> GetInfoAsync(DeviceConnection connection, CancellationToken cancellationToken)
    {
        try
        {
            await using var session = await ZktecoSession.OpenAsync(connection, logger, cancellationToken);
            var name = await session.QueryOptionAsync("~DeviceName", cancellationToken);
            var serial = await session.QueryOptionAsync("~SerialNumber", cancellationToken);
            var platform = await session.QueryOptionAsync("~Platform", cancellationToken);
            var mac = await session.QueryOptionAsync("~MAC", cancellationToken);
            var firmware = await session.GetVersionAsync(cancellationToken);
            var info = new DeviceInfoDto(
                "ZKTeco",
                string.IsNullOrWhiteSpace(platform) ? name : platform,
                serial,
                firmware,
                "ZKTeco attendance terminal",
                mac,
                name);
            return new DeviceInfoResult(true, "ZKTeco device connected and responded.", DeviceErrorCode.None, info);
        }
        catch (ZktecoProtocolException ex)
        {
            logger.LogWarning("ZKTeco device info failed ({Code}): {Message}", ex.Code, ex.Message);
            return new DeviceInfoResult(false, ex.Message, ex.Code, null);
        }
    }

    public async Task<DevicePunchPullResult> PullPunchesAsync(DeviceConnection connection, DateTimeOffset since, CancellationToken cancellationToken)
    {
        try
        {
            await using var session = await ZktecoSession.OpenAsync(connection, logger, cancellationToken);
            var count = await session.GetAttendanceCountAsync(cancellationToken);
            if (count == 0)
                return new DevicePunchPullResult(true, "ZKTeco reports no attendance records.", Array.Empty<DevicePunch>());

            var buffer = await session.ReadAttendanceBufferAsync(cancellationToken);
            var punches = ParseAttendance(buffer, count, connection, since);
            return new DevicePunchPullResult(true, $"ZKTeco returned {punches.Count} attendance records.", punches);
        }
        catch (ZktecoProtocolException ex)
        {
            logger.LogWarning("ZKTeco attendance pull failed ({Code}): {Message}", ex.Code, ex.Message);
            return new DevicePunchPullResult(false, ex.Message, Array.Empty<DevicePunch>(), false, ex.Code);
        }
    }

    private static List<DevicePunch> ParseAttendance(byte[] data, int count, DeviceConnection connection, DateTimeOffset since)
    {
        if (data.Length < 4 || count <= 0) return [];
        var declared = BinaryPrimitives.ReadUInt32LittleEndian(data);
        var payload = data.AsSpan(4);
        if (declared == 0 || declared > (uint)payload.Length)
            throw new ZktecoProtocolException(DeviceErrorCode.InvalidResponse, "ZKTeco attendance buffer is shorter than its declared length.");
        if (declared % (uint)count != 0)
            throw new ZktecoProtocolException(DeviceErrorCode.InvalidResponse, "ZKTeco attendance buffer length does not align to its record count.");
        var usable = checked((int)declared);
        var recordSize = usable / count;
        if (recordSize is not (16 or 40))
            throw new ZktecoProtocolException(DeviceErrorCode.IncompatibleFirmware,
                $"ZKTeco attendance record size {recordSize} is not supported (expected 16 or 40 bytes). No records were imported.");
        var zone = ResolveDeviceZone(connection);
        var punches = new List<DevicePunch>(count);
        for (var index = 0; index < count; index++)
        {
            var offset = index * recordSize;
            if (offset + recordSize > usable) break;
            var record = payload.Slice(offset, recordSize);
            // 40-byte layout matches the public pyzk parser: <H (uid) 24s (employee code) B (status) 4s (time) B (punch) 8s (reserved)>.
            var (employeeCode, timestamp, status, punch) = recordSize == 40
                ? (Encoding.ASCII.GetString(record.Slice(2, 24)).TrimEnd('\0').Trim(),
                    BinaryPrimitives.ReadUInt32LittleEndian(record.Slice(27, 4)), record[26], record[31])
                : (BinaryPrimitives.ReadUInt32LittleEndian(record).ToString(System.Globalization.CultureInfo.InvariantCulture),
                    BinaryPrimitives.ReadUInt32LittleEndian(record.Slice(4, 4)), record[8], record[9]);
            if (string.IsNullOrWhiteSpace(employeeCode)) continue;
            if (!TryDecodeTime(timestamp, out var local)) continue;
            var utc = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), zone);
            var time = new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc));
            if (time < since.ToUniversalTime()) continue;
            punches.Add(new DevicePunch(employeeCode, time, VerifyType(punch), Direction(status), null,
                $"{{\"status\":{status},\"punch\":{punch},\"recordSize\":{recordSize}}}", null));
        }
        return punches;
    }

    private static bool TryDecodeTime(uint value, out DateTime local)
    {
        local = default;
        long seconds = value % 60; value /= 60;
        long minute = value % 60; value /= 60;
        long hour = value % 24; value /= 24;
        long day = value % 31 + 1; value /= 31;
        long month = value % 12 + 1; value /= 12;
        long year = value + 2000;
        if (year is < 2000 or > 2100 || month is < 1 or > 12 || day < 1 || day > DateTime.DaysInMonth((int)year, (int)month)
            || hour > 23 || minute > 59 || seconds > 59) return false;
        local = new DateTime((int)year, (int)month, (int)day, (int)hour, (int)minute, (int)seconds, DateTimeKind.Unspecified);
        return true;
    }

    private static string Direction(byte status) => status switch
    {
        0 or 3 or 4 => "in",
        1 or 2 or 5 => "out",
        _ => "unknown"
    };

    private static string VerifyType(byte punch) => punch switch
    {
        0 => "password",
        1 => "fingerprint",
        2 => "card",
        3 => "face",
        _ => "unknown"
    };

    private static TimeZoneInfo ResolveDeviceZone(DeviceConnection connection)
    {
        if (string.IsNullOrWhiteSpace(connection.TimeZone)) return TimeZoneInfo.Utc;
        try { return TimeZoneInfo.FindSystemTimeZoneById(connection.TimeZone.Trim()); }
        catch (Exception exception) when (exception is TimeZoneNotFoundException or InvalidTimeZoneException) { return TimeZoneInfo.Utc; }
    }

    public Task<DeviceEventPullResult> PullAccessEventsAsync(DeviceConnection connection, DateTimeOffset since, CancellationToken cancellationToken)
        => Task.FromResult(new DeviceEventPullResult(false,
            "ZKTeco attendance logs are not access-control events; access-event pull is unsupported and no event was fabricated.",
            Array.Empty<DeviceAccessEvent>(), DeviceErrorCode.UnsupportedOperation, false));

    public Task<DeviceDriverOperationResult> SyncAsync(DeviceConnection connection, CancellationToken cancellationToken) => Task.FromResult(Unsupported("synchronization"));
    public Task<DeviceDriverOperationResult> UnlockAsync(DeviceConnection connection, int doorIndex, int seconds, CancellationToken cancellationToken) => Task.FromResult(Unsupported("door control"));
    public Task<DeviceDriverOperationResult> LockAsync(DeviceConnection connection, int doorIndex, CancellationToken cancellationToken) => Task.FromResult(Unsupported("door control"));
    public Task<DeviceDoorStatusResult> GetDoorStatusAsync(DeviceConnection connection, int doorIndex, CancellationToken cancellationToken)
        => Task.FromResult(new DeviceDoorStatusResult(false, Unsupported("door status").Message, DeviceErrorCode.UnsupportedOperation, null));
    public Task<DeviceEnrollmentResult> EnrollAsync(DeviceConnection connection, string employeeCode, string credentialType, CancellationToken cancellationToken)
        => Task.FromResult(new DeviceEnrollmentResult(false, Unsupported("credential enrollment").Message, null, false, DeviceErrorCode.UnsupportedOperation));
    public Task<DeviceDriverOperationResult> SyncEmployeeAccessAsync(DeviceConnection connection, string employeeCode, Guid? accessLevelId, CancellationToken cancellationToken) => Task.FromResult(Unsupported("employee access synchronization"));
    public Task<DeviceDriverOperationResult> SyncEmployeeAsync(DeviceConnection connection, DeviceUserRecord user, CancellationToken cancellationToken) => Task.FromResult(Unsupported("employee synchronization"));
    public Task<DeviceDriverOperationResult> SyncCardAsync(DeviceConnection connection, DeviceCardRecord card, CancellationToken cancellationToken) => Task.FromResult(Unsupported("card synchronization"));

    private static DeviceDriverOperationResult Unsupported(string operation)
    {
        var message = $"ZKTeco {operation} is not implemented by this read-only TCP driver; no command was sent.";
        return new DeviceDriverOperationResult(false, message, false, DeviceErrorCode.UnsupportedOperation);
    }
}
