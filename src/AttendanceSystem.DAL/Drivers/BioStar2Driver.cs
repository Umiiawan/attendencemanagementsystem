using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using AttendanceSystem.Application.Common.Network;
using AttendanceSystem.Application.DTOs.Devices;
using Microsoft.Extensions.Logging;

namespace AttendanceSystem.DAL.Drivers;

/// <summary>Suprema BioStar 2 New Local API (2.7.10+). One configured terminal per local HTTPS server endpoint.
/// Physical terminal connectivity is reported by middleware, not inferred from the HTTPS connection.</summary>
public sealed class BioStar2Driver(ILogger<BioStar2Driver> logger, HttpMessageHandler? handler = null) : IDeviceDriver, IDisposable
{
    private readonly BoundedDeviceHttpClient http = new(logger, handler);
    private string? session;
    private readonly SemaphoreSlim operation = new(1, 1);
    private const int Limit = 100;
    public string Brand => "suprema-biostar2";
    public DeviceCapability Capabilities => DeviceCapability.ConnectionTest | DeviceCapability.DeviceInfo | DeviceCapability.DoorEvents | DeviceCapability.Health;
    public bool SupportsCredentialEnrollment => false;
    public void Dispose() => http.Dispose();

    private sealed class ApiFailure(DeviceErrorCode code, string message) : Exception(message) { public DeviceErrorCode Code => code; }
    private static ApiFailure Invalid() => new(DeviceErrorCode.InvalidResponse, "BioStar 2 response was invalid; checkpoint retained.");
    private static string? Value(JsonElement e, string key) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(key, out var v)
        && v.ValueKind is JsonValueKind.String or JsonValueKind.Number ? v.ToString() : null;
    private static JsonElement Child(JsonElement e, string key) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(key, out var v) ? v : default;
    private static bool Safe(string? value, int max = 100) => !string.IsNullOrWhiteSpace(value) && value.Length <= max && !value.Any(char.IsControl);
    private static bool NumericId(string? value) => Safe(value, 20) && value!.All(char.IsAsciiDigit);
    private static string Iso(DateTimeOffset t) => t.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);

    private async Task<JsonElement> Request(DeviceConnection c, HttpMethod method, string path, object? payload, CancellationToken ct, bool login = false, bool probe = false)
    {
        if (c.Protocol != "https" || !IPAddress.TryParse(c.IpAddress, out var ip) || !SubnetCalculator.IsPrivateOrLinkLocal(ip)
            || !BoundedDeviceHttpClient.TryBuildUri(c, path, out var uri, out _))
            throw new ApiFailure(DeviceErrorCode.InvalidCredentials, "BioStar 2 requires a private LAN IP and trusted HTTPS.");
        using var req = new HttpRequestMessage(method, uri);
        if (payload is not null) req.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
        if (!login && session is not null) req.Headers.Add("bs-session-id", session);
        // Application credentials are sent in the login body only, never as HTTP challenge credentials.
        var result = await http.SendAsync(c with { Username = null, Password = null }, req, ct, login ? response =>
        {
            if (response.Headers.TryGetValues("bs-session-id", out var values))
            {
                var candidates = values.ToArray();
                if (candidates.Length == 1 && Safe(candidates[0], 256) && candidates[0].All(char.IsAsciiHexDigit))
                    session = candidates[0];
            }
        } : null);
        if (result.Error is { } error) throw new ApiFailure(error.Code, error.Message);
        if (probe)
        {
            // A generic 401 from a router/web server must not trigger a vendor credential prompt.
            try
            {
                using var body = JsonDocument.Parse(result.Body);
                if (Value(Child(body.RootElement, "Response"), "code") == "10")
                    throw new ApiFailure(DeviceErrorCode.AuthenticationFailed, "BioStar 2 login-required response observed.");
            }
            catch (JsonException) { }
            throw Invalid();
        }
        if (result.Status != HttpStatusCode.OK) throw new ApiFailure(BoundedDeviceHttpClient.MapStatus(result.Status), "BioStar 2 HTTP request failed.");
        try
        {
            using var doc = JsonDocument.Parse(result.Body, new JsonDocumentOptions { MaxDepth = 32 });
            var root = doc.RootElement;
            var code = Value(Child(root, "Response"), "code");
            if (code is "101" or "10") throw new ApiFailure(DeviceErrorCode.AuthenticationFailed, "BioStar 2 credentials or session were rejected.");
            if (code != "0") throw Invalid();
            return root.Clone();
        }
        catch (JsonException) { throw Invalid(); }
    }

    public async Task<bool> ProbeAuthenticationAsync(DeviceConnection c, CancellationToken ct)
    {
        await operation.WaitAsync(ct);
        try { await Request(c, HttpMethod.Get, "/api/devices", null, ct, probe: true); return false; }
        catch (ApiFailure e) { return e.Code == DeviceErrorCode.AuthenticationFailed; }
        finally { operation.Release(); }
    }

    private async Task Login(DeviceConnection c, CancellationToken ct)
    {
        session = null;
        if (string.IsNullOrWhiteSpace(c.Username) || string.IsNullOrEmpty(c.Password))
            throw new ApiFailure(DeviceErrorCode.InvalidCredentials, "BioStar 2 local account credentials are required.");
        await Request(c, HttpMethod.Post, "/api/login", new { User = new { login_id = c.Username, password = c.Password } }, ct, true);
        if (session is null) throw Invalid();
    }

    private async Task Logout(DeviceConnection c)
    {
        if (session is null) return;
        try { using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(2)); await Request(c, HttpMethod.Post, "/api/logout", null, deadline.Token); }
        catch (Exception e) when (e is ApiFailure or OperationCanceledException) { /* local session is discarded even if server is offline */ }
        finally { session = null; }
    }

    private async Task<(string Id, DeviceInfoDto Info, bool Connected)> Resolve(DeviceConnection c, CancellationToken ct)
    {
        var root = await Request(c, HttpMethod.Get, "/api/devices", null, ct);
        var rows = Child(Child(root, "DeviceCollection"), "rows");
        if (rows.ValueKind != JsonValueKind.Array || rows.GetArrayLength() > 1000) throw Invalid();
        var selected = rows.EnumerateArray().Where(row => c.VendorDeviceId is null || Value(row, "id") == c.VendorDeviceId).ToArray();
        if (selected.Length != 1)
            throw new ApiFailure(DeviceErrorCode.InvalidCredentials, "Select the numeric BioStar 2 device ID in the serial-number field; automatic verification requires exactly one visible device.");
        var device = selected[0];
        var id = Value(device, "id");
        var status = Value(device, "status");
        if (!NumericId(id) || status is not ("0" or "1" or "2")) throw Invalid();
        var model = Value(Child(device, "device_type_id"), "name");
        var firmware = Value(device, "firmware_version");
        return (id!, new("Suprema", Safe(model, 50) ? model : null, id, Safe(firmware) ? firmware : null, "BioStar 2 managed terminal", null, null), status == "1");
    }

    private async Task<JsonElement> Search(DeviceConnection c, string id, DateTimeOffset start, DateTimeOffset end, CancellationToken ct)
    {
        var root = await Request(c, HttpMethod.Post, "/api/events/search", new
        {
            Query = new { limit = Limit, conditions = new[] {
                new { column = "device_id.id", @operator = 0, values = new[] { id } },
                new { column = "server_datetime", @operator = 3, values = new[] { "'" + Iso(start) + "'", "'" + Iso(end) + "'" } }
            } }
        }, ct);
        var rows = Child(Child(root, "EventCollection"), "rows");
        if (rows.ValueKind != JsonValueKind.Array || rows.GetArrayLength() > Limit) throw Invalid();
        return rows;
    }

    public async Task<DeviceInfoResult> GetInfoAsync(DeviceConnection c, CancellationToken ct)
    {
        await operation.WaitAsync(ct);
        try
        {
            await Login(c, ct);
            var terminal = await Resolve(c, ct);
            var now = DateTimeOffset.UtcNow;
            await Search(c, terminal.Id, now.AddMilliseconds(-1), now, ct);
            if (!terminal.Connected) return new(false, "BioStar 2 reports terminal disconnected or synchronization error.", DeviceErrorCode.NetworkUnreachable, terminal.Info);
            return new(true, "BioStar 2 local API and event search verified; terminal health is checked separately.", DeviceErrorCode.None, terminal.Info);
        }
        catch (ApiFailure e) { return new(false, e.Message, e.Code, null); }
        finally { try { await Logout(c); } finally { operation.Release(); } }
    }

    public async Task<DeviceConnectionCheck> TestConnectionAsync(DeviceConnection c, CancellationToken ct)
    {
        await operation.WaitAsync(ct);
        try
        {
            await Login(c, ct);
            var terminal = await Resolve(c, ct);
            return terminal.Connected ? new(true, "BioStar 2 reports terminal connected.", null) :
                new(false, "BioStar 2 reports terminal disconnected or synchronization error.", null, DeviceErrorCode.NetworkUnreachable);
        }
        catch (ApiFailure e) { return new(false, e.Message, null, e.Code); }
        finally { try { await Logout(c); } finally { operation.Release(); } }
    }

    public async Task<DeviceEventPullResult> PullAccessEventsAsync(DeviceConnection c, DateTimeOffset since, CancellationToken ct)
    {
        await operation.WaitAsync(ct);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(120));
        var token = deadline.Token;
        try
        {
            await Login(c, token);
            var terminal = await Resolve(c, token);
            // Allow delayed device-to-server uploads: query server receipt time, retain physical UTC time in events.
            var end = DateTimeOffset.FromUnixTimeMilliseconds(DateTimeOffset.UtcNow.AddSeconds(-5).ToUnixTimeMilliseconds());
            var start = DateTimeOffset.FromUnixTimeMilliseconds(since.AddSeconds(-1).ToUnixTimeMilliseconds());
            if (end < start) return new(true, "No completed BioStar 2 receipt window yet.", []);
            var windows = new Stack<(DateTimeOffset Start, DateTimeOffset End)>();
            windows.Push((start, end));
            var events = new Dictionary<string, DeviceAccessEvent>();
            for (var requests = 0; windows.Count > 0; requests++)
            {
                if (requests >= 128) throw Invalid();
                var window = windows.Pop();
                var rows = await Search(c, terminal.Id, window.Start, window.End, token);
                if (rows.GetArrayLength() == Limit)
                {
                    var a = window.Start.ToUnixTimeMilliseconds(); var b = window.End.ToUnixTimeMilliseconds();
                    if (a == b) throw Invalid();
                    var mid = a + (b - a) / 2;
                    windows.Push((DateTimeOffset.FromUnixTimeMilliseconds(mid + 1), window.End));
                    windows.Push((window.Start, DateTimeOffset.FromUnixTimeMilliseconds(mid)));
                    continue;
                }
                foreach (var row in rows.EnumerateArray())
                {
                    var item = Normalize(row, terminal.Id, window.Start, window.End);
                    if (item is null) continue; // Non-access system logs are not attendance or access events.
                    if (events.TryGetValue(item.VendorEventId!, out var prior) && prior != item) throw Invalid();
                    events.TryAdd(item.VendorEventId!, item);
                    if (events.Count > 10000) throw Invalid();
                }
            }
            return new(true, $"BioStar 2 returned {events.Count} access events.", events.Values.OrderBy(e => e.EventTime).ToArray()) { NextCursor = end };
        }
        catch (ApiFailure e) { return new(false, e.Message, [], e.Code); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return new(false, "BioStar 2 query timed out; checkpoint retained.", [], DeviceErrorCode.Timeout); }
        finally { try { await Logout(c); } finally { operation.Release(); } }
    }

    private static DateTimeOffset ParseUtc(string? text)
    {
        if (text is null || !text.EndsWith('Z') || !DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var t)) throw Invalid();
        return t;
    }

    internal static DeviceAccessEvent? Normalize(JsonElement row, string terminalId, DateTimeOffset start, DateTimeOffset end)
    {
        var id = Value(row, "id");
        var receipt = ParseUtc(Value(row, "server_datetime"));
        if (!NumericId(id) || Value(Child(row, "device_id"), "id") != terminalId || receipt < start || receipt > end ||
            !ushort.TryParse(Value(Child(row, "event_type_id"), "code"), NumberStyles.None, CultureInfo.InvariantCulture, out var code)) throw Invalid();
        // Authentication success is NOT proof of a door grant, and none of these events is a T&A punch.
        var result = (code & 0xff00) switch
        {
            0x1000 or 0x1300 or 0x1600 => "auth_success",
            0x1100 or 0x1400 or 0x1700 or 0x1800 or 0x1900 => "denied",
            _ => null
        };
        if (result is null) return null;
        var time = ParseUtc(Value(row, "datetime"));
        var employee = Value(Child(row, "user_id"), "user_id") ?? "";
        if (employee.Length > 100 || employee.Any(char.IsControl)) throw Invalid();
        // Vendor door IDs are not local door indexes. Do not translate them into an unrelated door.
        return new(employee, time, result, "biostar-authentication", null, terminalId + ":" + id, null) { SkipDoorMapping = true };
    }

    private static DeviceDriverOperationResult Unsupported() => new(false, "Unsupported by read-only BioStar 2 local access adapter.", false, DeviceErrorCode.UnsupportedOperation);
    public Task<DevicePunchPullResult> PullPunchesAsync(DeviceConnection c, DateTimeOffset since, CancellationToken ct) => Task.FromResult(new DevicePunchPullResult(false, "Access events are not attendance punches.", [], false, DeviceErrorCode.UnsupportedOperation));
    public Task<DeviceDriverOperationResult> SyncAsync(DeviceConnection c, CancellationToken ct) => Task.FromResult(Unsupported());
    public Task<DeviceDriverOperationResult> UnlockAsync(DeviceConnection c, int doorIndex, int seconds, CancellationToken ct) => Task.FromResult(Unsupported());
    public Task<DeviceDriverOperationResult> LockAsync(DeviceConnection c, int doorIndex, CancellationToken ct) => Task.FromResult(Unsupported());
    public Task<DeviceDoorStatusResult> GetDoorStatusAsync(DeviceConnection c, int doorIndex, CancellationToken ct) => Task.FromResult(new DeviceDoorStatusResult(false, Unsupported().Message, DeviceErrorCode.UnsupportedOperation, null));
    public Task<DeviceEnrollmentResult> EnrollAsync(DeviceConnection c, string employeeCode, string credentialType, CancellationToken ct) => Task.FromResult(new DeviceEnrollmentResult(false, Unsupported().Message, null, false, DeviceErrorCode.UnsupportedOperation));
    public Task<DeviceDriverOperationResult> SyncEmployeeAccessAsync(DeviceConnection c, string employeeCode, Guid? accessLevelId, CancellationToken ct) => Task.FromResult(Unsupported());
    public Task<DeviceDriverOperationResult> SyncEmployeeAsync(DeviceConnection c, DeviceUserRecord user, CancellationToken ct) => Task.FromResult(Unsupported());
    public Task<DeviceDriverOperationResult> SyncCardAsync(DeviceConnection c, DeviceCardRecord card, CancellationToken ct) => Task.FromResult(Unsupported());
}
