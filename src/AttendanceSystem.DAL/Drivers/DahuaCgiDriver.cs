using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using AttendanceSystem.Application.Common.Network;
using AttendanceSystem.Application.DTOs.Devices;
using Microsoft.Extensions.Logging;

namespace AttendanceSystem.DAL.Drivers;

/// <summary>Read-only Dahua ASI3/6/7 CGI access records. Does not equate physical entry/exit to attendance.</summary>
public sealed class DahuaCgiDriver(ILogger<DahuaCgiDriver> logger, HttpMessageHandler? handler = null) : IDeviceDriver, IDisposable
{
    private readonly BoundedDeviceHttpClient _http = new(logger, handler);
    private const int PageSize = 100;
    private const int MaxRequests = 128;
    private const int MaxEvents = 10_000;
    private static readonly Regex Family = new(@"^(?:DH-|DHI-)?ASI[367][0-9]{3}[A-Z0-9-]*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex RecordKey = new(@"^records\[([0-9]{1,3})\]\.([A-Za-z0-9]+)$", RegexOptions.CultureInvariant);
    public string Brand => "dahua";
    public bool SupportsCredentialEnrollment => false;
    public DeviceCapability Capabilities => DeviceCapability.ConnectionTest | DeviceCapability.DeviceInfo | DeviceCapability.DoorEvents | DeviceCapability.Health;
    public void Dispose() => _http.Dispose();

    public async Task<DeviceInfoResult> GetInfoAsync(DeviceConnection connection, CancellationToken ct)
    {
        var system = await GetAsync(connection, "/cgi-bin/magicBox.cgi?action=getSystemInfo", ct);
        if (system.Code != DeviceErrorCode.None) return new(false, system.Message, system.Code, null);
        if (!TryFields(system.Body, out var fields) || !fields.TryGetValue("deviceType", out var model) ||
            !fields.TryGetValue("serialNumber", out var serial) || !IsMetadata(serial) || !IsMetadata(model))
            return new(false, "Dahua CGI device metadata was malformed.", DeviceErrorCode.InvalidResponse, null);
        if (!Family.IsMatch(model))
            return new(false, "Model is outside documented Dahua ASI3/6/7 access-controller families.", DeviceErrorCode.UnsupportedOperation, null);
        // Verify the access-record endpoint itself, rather than accepting a camera's metadata or a port hint.
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var probe = await GetAsync(connection, RecordPath(now, now, 1), ct);
        if (probe.Code != DeviceErrorCode.None) return new(false, probe.Message, probe.Code, null);
        if (!TryPage(probe.Body, 1, now, now, out _, out _))
            return new(false, "Dahua access-record verification response was invalid.", DeviceErrorCode.InvalidResponse, null);
        var vendor = await GetAsync(connection, "/cgi-bin/magicBox.cgi?action=getVendor", ct);
        var version = await GetAsync(connection, "/cgi-bin/magicBox.cgi?action=getSoftwareVersion", ct);
        string? manufacturer = vendor.Code == DeviceErrorCode.None && TryFields(vendor.Body, out var v) &&
            v.TryGetValue("vendor", out var name) && IsMetadata(name) ? name : null;
        string? firmware = version.Code == DeviceErrorCode.None && TryFields(version.Body, out var f) &&
            f.TryGetValue("version", out var ver) && IsMetadata(ver) ? ver : null;
        return new(true, "Dahua CGI access-record protocol verified; physical compatibility remains unverified.", DeviceErrorCode.None,
            new DeviceInfoDto(manufacturer, model, serial, firmware, "AccessControl", null, null));
    }

    public async Task<DeviceConnectionCheck> TestConnectionAsync(DeviceConnection connection, CancellationToken ct)
    {
        var info = await GetInfoAsync(connection, ct);
        return new(info.Succeeded, info.Message, null, info.Code);
    }

    public async Task<DeviceEventPullResult> PullAccessEventsAsync(DeviceConnection connection, DateTimeOffset since, CancellationToken ct)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(120));
        var token = deadline.Token;
        try
        {
            var info = await GetInfoAsync(connection, token);
            if (!info.Succeeded) return Failure(info.Code, info.Message);
            var start = since.ToUnixTimeSeconds();
            var end = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            if (start < 0 || start > end) return Failure(DeviceErrorCode.InvalidResponse, "Invalid access-event time window.");
            var windows = new Stack<(long Start, long End)>();
            windows.Push((start, end));
            var events = new Dictionary<string, DeviceAccessEvent>(StringComparer.Ordinal);
            for (var requests = 0; windows.Count > 0; requests++)
            {
                if (requests >= MaxRequests) return Failure(DeviceErrorCode.InvalidResponse, "Dahua access-event query budget exceeded; checkpoint retained.");
                var window = windows.Pop();
                var response = await GetAsync(connection, RecordPath(window.Start, window.End, PageSize), token);
                if (response.Code != DeviceErrorCode.None) return Failure(response.Code, response.Message);
                if (!TryPage(response.Body, PageSize, window.Start, window.End, out var total, out var page))
                    return Failure(DeviceErrorCode.InvalidResponse, "Dahua access-event response was malformed; checkpoint retained.");
                if (total > page.Count)
                {
                    // Split inclusive second-based windows rather than skipping records sharing a timestamp.
                    if (window.Start == window.End) return Failure(DeviceErrorCode.InvalidResponse, "Too many Dahua records in one second; checkpoint retained.");
                    var mid = window.Start + (window.End - window.Start) / 2;
                    windows.Push((mid + 1, window.End)); windows.Push((window.Start, mid));
                    continue;
                }
                foreach (var item in page)
                {
                    if (events.TryGetValue(item.VendorEventId!, out var existing) && existing != item)
                        return Failure(DeviceErrorCode.InvalidResponse, "Conflicting Dahua record identity; checkpoint retained.");
                    events.TryAdd(item.VendorEventId!, item);
                    if (events.Count > MaxEvents) return Failure(DeviceErrorCode.InvalidResponse, "Dahua access-event limit exceeded; checkpoint retained.");
                }
            }
            return new(true, $"Dahua returned {events.Count} access events.", events.Values.OrderBy(e => e.EventTime).ThenBy(e => e.VendorEventId).ToArray());
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        { return Failure(DeviceErrorCode.Timeout, "Dahua access-event deadline exceeded; checkpoint retained."); }
    }

    private async Task<(DeviceErrorCode Code, string Message, string Body)> GetAsync(DeviceConnection connection, string path, CancellationToken ct)
    {
        // Never allow vendor responses or user hostnames to redirect this adapter outside the local LAN.
        if (!IPAddress.TryParse(connection.IpAddress, out var ip) || !SubnetCalculator.IsPrivateOrLinkLocal(ip) ||
            connection.Protocol is not ("http" or "https") || !BoundedDeviceHttpClient.TryBuildUri(connection, path, out var uri, out _))
            return (DeviceErrorCode.InvalidCredentials, "Dahua CGI requires a local IP and HTTP or HTTPS.", "");
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        var (status, body, error) = await _http.SendAsync(connection, request, ct);
        if (error is not null) return (error.Value.Code, error.Value.Message, "");
        return status == HttpStatusCode.OK ? (DeviceErrorCode.None, "", body) :
            (BoundedDeviceHttpClient.MapStatus(status), $"Dahua CGI returned HTTP {(int)status}.", "");
    }

    private static string RecordPath(long start, long end, int count) => FormattableString.Invariant(
        $"/cgi-bin/recordFinder.cgi?action=find&name=AccessControlCardRec&StartTime={start}&EndTime={end}&count={count}");
    private static bool IsMetadata(string value) => value.Length is > 0 and <= 128 && !value.Any(char.IsControl) && !value.Contains('<');
    private static bool TryFields(string body, out Dictionary<string, string> fields)
    {
        fields = new(StringComparer.OrdinalIgnoreCase);
        foreach (var line in body.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var split = line.IndexOf('=');
            if (split <= 0 || !fields.TryAdd(line[..split], line[(split + 1)..])) return false;
        }
        return fields.Count > 0;
    }
    internal static bool TryPage(string body, int max, long start, long end, out int total, out List<DeviceAccessEvent> events)
    {
        total = 0; events = [];
        if (!TryFields(body, out var fields) || !fields.TryGetValue("totalCount", out var t) || !int.TryParse(t, NumberStyles.None, CultureInfo.InvariantCulture, out total) ||
            !fields.TryGetValue("found", out var f) || !int.TryParse(f, NumberStyles.None, CultureInfo.InvariantCulture, out var found) || found > max || total < found || (total > 0 && found == 0)) return false;
        var rows = new Dictionary<int, Dictionary<string, string>>();
        foreach (var pair in fields)
        {
            if (pair.Key.Equals("totalCount", StringComparison.OrdinalIgnoreCase) || pair.Key.Equals("found", StringComparison.OrdinalIgnoreCase)) continue;
            var match = RecordKey.Match(pair.Key);
            if (!match.Success || !int.TryParse(match.Groups[1].Value, out var index) || index >= found) return false;
            if (!rows.TryGetValue(index, out var row)) rows[index] = row = new(StringComparer.OrdinalIgnoreCase);
            if (!row.TryAdd(match.Groups[2].Value, pair.Value)) return false;
        }
        if (rows.Count != found) return false;
        foreach (var row in rows.Values)
        {
            if (!row.TryGetValue("RecNo", out var rec) || !long.TryParse(rec, NumberStyles.None, CultureInfo.InvariantCulture, out var recNo) ||
                !row.TryGetValue("CreateTime", out var rawTime) || !long.TryParse(rawTime, NumberStyles.None, CultureInfo.InvariantCulture, out var time) || time < start || time > end || time > 253402300799L ||
                !row.TryGetValue("UserID", out var employee) || employee.Length > 128 || employee.Any(char.IsControl) ||
                !row.TryGetValue("Status", out var status) || status is not ("0" or "1")) return false;
            int? door = row.TryGetValue("Door", out var rawDoor) && int.TryParse(rawDoor, out var d) && d >= 0 ? d : null;
            // Do not retain raw vendor fields: the protocol can include passwords, identity numbers and image URLs.
            events.Add(new(employee, DateTimeOffset.FromUnixTimeSeconds(time), status == "1" ? "granted" : "denied", status == "0" ? "device-denied" : null,
                door, recNo.ToString(CultureInfo.InvariantCulture), null));
        }
        return true;
    }
    private static DeviceEventPullResult Failure(DeviceErrorCode code, string message) => new(false, message, [], code, true);
    private static DeviceDriverOperationResult Unsupported() => new(false, "Operation is unsupported by the read-only Dahua CGI adapter.", false, DeviceErrorCode.UnsupportedOperation);
    public Task<DevicePunchPullResult> PullPunchesAsync(DeviceConnection c, DateTimeOffset since, CancellationToken ct) => Task.FromResult(new DevicePunchPullResult(false, "Access records are not attendance punches.", [], false, DeviceErrorCode.UnsupportedOperation));
    public Task<DeviceDriverOperationResult> SyncAsync(DeviceConnection c, CancellationToken ct) => Task.FromResult(Unsupported());
    public Task<DeviceDriverOperationResult> UnlockAsync(DeviceConnection c, int doorIndex, int seconds, CancellationToken ct) => Task.FromResult(Unsupported());
    public Task<DeviceDriverOperationResult> LockAsync(DeviceConnection c, int doorIndex, CancellationToken ct) => Task.FromResult(Unsupported());
    public Task<DeviceDoorStatusResult> GetDoorStatusAsync(DeviceConnection c, int doorIndex, CancellationToken ct) => Task.FromResult(new DeviceDoorStatusResult(false, Unsupported().Message, DeviceErrorCode.UnsupportedOperation, null));
    public Task<DeviceEnrollmentResult> EnrollAsync(DeviceConnection c, string employeeCode, string credentialType, CancellationToken ct) => Task.FromResult(new DeviceEnrollmentResult(false, Unsupported().Message, null, false, DeviceErrorCode.UnsupportedOperation));
    public Task<DeviceDriverOperationResult> SyncEmployeeAccessAsync(DeviceConnection c, string employeeCode, Guid? accessLevelId, CancellationToken ct) => Task.FromResult(Unsupported());
    public Task<DeviceDriverOperationResult> SyncEmployeeAsync(DeviceConnection c, DeviceUserRecord user, CancellationToken ct) => Task.FromResult(Unsupported());
    public Task<DeviceDriverOperationResult> SyncCardAsync(DeviceConnection c, DeviceCardRecord card, CancellationToken ct) => Task.FromResult(Unsupported());
}
