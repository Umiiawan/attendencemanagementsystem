using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using AttendanceSystem.Application.Common.Network;
using AttendanceSystem.Application.DTOs.Devices;
using Microsoft.Extensions.Logging;

namespace AttendanceSystem.DAL.Drivers;

/// <summary>Official Anviz Local Web API V1.0, operator-managed local SDK service.
/// Reads only already-connected devices; never executes discovery on an uncontrolled remote subnet,
/// consumes a destructive new-record pointer, or downloads biometric templates.</summary>
public sealed class AnvizLocalDriver(ILogger<AnvizLocalDriver> logger, HttpMessageHandler? handler = null) : IDeviceDriver, IDisposable
{
    private readonly BoundedDeviceHttpClient http = new(logger, handler);
    private const int MaxRecords = 10000;
    private string? jwt;
    private readonly SemaphoreSlim operation = new(1, 1);
    public string Brand => "anviz-local";
    public bool SupportsCredentialEnrollment => false;
    public DeviceCapability Capabilities => DeviceCapability.ConnectionTest | DeviceCapability.DeviceInfo | DeviceCapability.AttendanceEvents | DeviceCapability.DoorEvents | DeviceCapability.Health;
    public void Dispose() => http.Dispose();
    private sealed class Failure(DeviceErrorCode code, string message) : Exception(message) { public DeviceErrorCode Code => code; }
    private static Failure Invalid() => new(DeviceErrorCode.InvalidResponse, "Anviz local API response was invalid or incomplete; checkpoint retained.");
    private static JsonElement Child(JsonElement e, string key) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(key, out var v) ? v : default;
    private static string? Value(JsonElement e, string key) => Child(e,key).ValueKind is JsonValueKind.String or JsonValueKind.Number ? Child(e,key).ToString() : null;
    private static bool Safe(string? value, int max) => !string.IsNullOrWhiteSpace(value) && value.Length <= max && !value.Any(char.IsControl);
    private static bool Id(string? value) => Safe(value, 10) && uint.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n > 0;

    private async Task<JsonElement> Post(DeviceConnection c, string path, object payload, CancellationToken ct, bool probe = false)
    {
        if (c.Protocol != "https" || !IPAddress.TryParse(c.IpAddress, out var ip) || !SubnetCalculator.IsPrivateOrLinkLocal(ip)
            || !BoundedDeviceHttpClient.TryBuildUri(c, path, out var uri, out _))
            throw new Failure(DeviceErrorCode.InvalidCredentials, "Anviz Local Web API requires a private LAN IP and trusted HTTPS.");
        using var req = new HttpRequestMessage(HttpMethod.Post, uri) { Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json") };
        if (jwt is not null) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", jwt);
        var response = await http.SendAsync(c with { Username = null, Password = null }, req, ct);
        if (response.Error is { } error) throw new Failure(error.Code, error.Message);
        if (probe)
        {
            try
            {
                using var body = JsonDocument.Parse(response.Body);
                if (response.Status == HttpStatusCode.Unauthorized && Value(body.RootElement,"code") == "401" &&
                    Value(body.RootElement,"message") is "Token expired." or "Missing Authorization Bearer token")
                    throw new Failure(DeviceErrorCode.AuthenticationFailed,"Anviz token-required response observed.");
            }
            catch (JsonException) { }
            throw Invalid();
        }
        if (response.Status != HttpStatusCode.OK) throw new Failure(response.Status switch
        {
            HttpStatusCode.NotFound => DeviceErrorCode.NetworkUnreachable,
            HttpStatusCode.BadGateway => DeviceErrorCode.NetworkUnreachable,
            _ => BoundedDeviceHttpClient.MapStatus(response.Status)
        }, "Anviz local API request failed.");
        try
        {
            using var doc = JsonDocument.Parse(response.Body, new JsonDocumentOptions { MaxDepth = 32 });
            if (Value(doc.RootElement,"code") != "200") throw Invalid();
            return doc.RootElement.Clone();
        }
        catch (JsonException) { throw Invalid(); }
    }
    public async Task<bool> ProbeAuthenticationAsync(DeviceConnection c, CancellationToken ct)
    {
        await operation.WaitAsync(ct);
        try { await Post(c, "/api/commands/execute", new { command = 23, payload = new {} }, ct, probe: true); return false; }
        catch (Failure e) { return e.Code == DeviceErrorCode.AuthenticationFailed; }
        finally { operation.Release(); }
    }

    private async Task Login(DeviceConnection c, CancellationToken ct)
    {
        jwt = null;
        if (string.IsNullOrEmpty(c.Password)) throw new Failure(DeviceErrorCode.InvalidCredentials, "Anviz Local Web API password is required.");
        var root = await Post(c, "/api/auth/token", new { password = c.Password }, ct);
        var token = Value(root,"access_token");
        if (Value(root,"token_type") != "Bearer" || !Safe(token, 4096) || token!.Any(ch => !char.IsAsciiLetterOrDigit(ch) && ch is not ('.' or '-' or '_'))) throw Invalid();
        jwt = token;
    }
    private async Task<JsonElement> Command(DeviceConnection c, int command, object payload, CancellationToken ct)
    {
        var root = await Post(c, "/api/commands/execute", new { command, payload }, ct);
        if (Value(root,"command") != command.ToString(CultureInfo.InvariantCulture)) throw Invalid();
        return root;
    }

    private async Task<(string DeviceId, DeviceInfoDto Info)> Resolve(DeviceConnection c, CancellationToken ct)
    {
        var root = await Command(c, 23, new {}, ct);
        var rows = Child(root,"records");
        if (rows.ValueKind != JsonValueKind.Array || rows.GetArrayLength() > 1000) throw Invalid();
        var selected = rows.EnumerateArray().Where(row => c.VendorDeviceId is null || Value(row,"device_id") == c.VendorDeviceId).ToArray();
        if (selected.Length != 1) throw new Failure(DeviceErrorCode.NetworkUnreachable, "Select one connected Anviz device by its numeric device ID (serial-number field).");
        var item = selected[0]; var id = Value(item,"device_id");
        var model = Value(item,"device_type"); var firmware = Value(item,"device_version");
        if (!Id(id) || !Safe(model,50) || !Safe(firmware,100)) throw Invalid();
        return (id!, new("Anviz", model, id, firmware, "Anviz Local API managed terminal", null, null));
    }

    public async Task<DeviceInfoResult> GetInfoAsync(DeviceConnection c, CancellationToken ct)
    {
        await operation.WaitAsync(ct);
        try { await Login(c,ct); var terminal = await Resolve(c,ct); return new(true,"Anviz Local Web API lists the connected terminal.",DeviceErrorCode.None,terminal.Info); }
        catch (Failure e) { return new(false,e.Message,e.Code,null); }
        finally { jwt = null; operation.Release(); }
    }

    public async Task<DeviceConnectionCheck> TestConnectionAsync(DeviceConnection c, CancellationToken ct)
    {
        var info = await GetInfoAsync(c,ct);
        return new(info.Succeeded,info.Message,null,info.Code);
    }

    // Read ALL records, rather than command 2 (new records): the SDK's new-record pointer
    // is not our durable checkpoint. Idempotent replay also captures late or out-of-order records.
    private async Task<(List<DevicePunch> Punches, List<DeviceAccessEvent> Access)> Pull(DeviceConnection c, CancellationToken ct)
    {
        await Login(c,ct);
        var terminal = await Resolve(c,ct);
        var root = await Command(c, 4, new { device_id = uint.Parse(terminal.DeviceId, CultureInfo.InvariantCulture) }, ct);
        var data = Child(root,"data");
        if (Value(data,"device_id") != terminal.DeviceId || !int.TryParse(Value(data,"totalcnt"), NumberStyles.None,CultureInfo.InvariantCulture,out var total) || total > MaxRecords) throw Invalid();
        var rows = Child(root,"records");
        if (total == 0 && rows.ValueKind == JsonValueKind.Undefined) return ([],[]);
        if (rows.ValueKind != JsonValueKind.Array || rows.GetArrayLength() != total || Value(root,"count") != total.ToString(CultureInfo.InvariantCulture)) throw Invalid();
        var zone = TimeZoneInfo.FindSystemTimeZoneById(c.TimeZone ?? throw new Failure(DeviceErrorCode.InvalidCredentials,"Anviz terminal time zone is required."));
        var punches = new List<DevicePunch>(); var access = new List<DeviceAccessEvent>(); var seen = new HashSet<string>();
        foreach (var row in rows.EnumerateArray())
        {
            var employee = Value(row,"userid"); var idx = Value(row,"curidx");
            if (!Id(employee) || !Id(idx) || !DateTime.TryParseExact(Value(row,"checktime"),"yyyy-MM-dd HH:mm:ss",CultureInfo.InvariantCulture,DateTimeStyles.None,out var local)
                || !byte.TryParse(Value(row,"rectype"),NumberStyles.None,CultureInfo.InvariantCulture,out var type) || zone.IsInvalidTime(local) || zone.IsAmbiguousTime(local)) throw Invalid();
            var time = new DateTimeOffset(local,zone.GetUtcOffset(local)).ToUniversalTime();
            var identity = terminal.DeviceId + ":" + idx + ":" + time.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
            if (!seen.Add(identity)) throw Invalid();
            // V1.0: 0/1 are IN/OUT, high bit indicates door opened. Door records are access only.
            if (type is 0 or 1) punches.Add(new(employee!,time,"unknown",type == 0 ? "in" : "out",VendorEventId:identity));
            else if (type is 128 or 129) access.Add(new(employee!,time,"granted","anviz-door-opened",null,identity,null) { SkipDoorMapping = true });
            else throw new Failure(DeviceErrorCode.UnsupportedOperation,"Anviz returned an undocumented record type; checkpoint retained.");
        }
        return (punches,access);
    }

    public async Task<DevicePunchPullResult> PullPunchesAsync(DeviceConnection c, DateTimeOffset since, CancellationToken ct)
    {
        await operation.WaitAsync(ct);
        try { var records = await Pull(c,ct); return new(true,"Anviz attendance records retrieved.",records.Punches); }
        catch (Failure e) { return new(false,e.Message,[],true,e.Code); }
        catch (TimeZoneNotFoundException) { return new(false,"Anviz terminal time zone is invalid.",[],true,DeviceErrorCode.InvalidCredentials); }
        catch (InvalidTimeZoneException) { return new(false,"Anviz terminal time zone is invalid.",[],true,DeviceErrorCode.InvalidCredentials); }
        finally { jwt = null; operation.Release(); }
    }
    public async Task<DeviceEventPullResult> PullAccessEventsAsync(DeviceConnection c, DateTimeOffset since, CancellationToken ct)
    {
        await operation.WaitAsync(ct);
        try { var records = await Pull(c,ct); return new(true,"Anviz access records retrieved.",records.Access); }
        catch (Failure e) { return new(false,e.Message,[],e.Code); }
        catch (TimeZoneNotFoundException) { return new(false,"Anviz terminal time zone is invalid.",[],DeviceErrorCode.InvalidCredentials); }
        catch (InvalidTimeZoneException) { return new(false,"Anviz terminal time zone is invalid.",[],DeviceErrorCode.InvalidCredentials); }
        finally { jwt = null; operation.Release(); }
    }
    private static DeviceDriverOperationResult Unsupported() => new(false,"Unsupported by read-only Anviz Local Web API adapter.",false,DeviceErrorCode.UnsupportedOperation);
    public Task<DeviceDriverOperationResult> SyncAsync(DeviceConnection c,CancellationToken ct)=>Task.FromResult(Unsupported());
    public Task<DeviceDriverOperationResult> UnlockAsync(DeviceConnection c,int d,int s,CancellationToken ct)=>Task.FromResult(Unsupported());
    public Task<DeviceDriverOperationResult> LockAsync(DeviceConnection c,int d,CancellationToken ct)=>Task.FromResult(Unsupported());
    public Task<DeviceDoorStatusResult> GetDoorStatusAsync(DeviceConnection c,int d,CancellationToken ct)=>Task.FromResult(new DeviceDoorStatusResult(false,Unsupported().Message,DeviceErrorCode.UnsupportedOperation,null));
    public Task<DeviceEnrollmentResult> EnrollAsync(DeviceConnection c,string e,string t,CancellationToken ct)=>Task.FromResult(new DeviceEnrollmentResult(false,Unsupported().Message,null,false,DeviceErrorCode.UnsupportedOperation));
    public Task<DeviceDriverOperationResult> SyncEmployeeAccessAsync(DeviceConnection c,string e,Guid? a,CancellationToken ct)=>Task.FromResult(Unsupported());
    public Task<DeviceDriverOperationResult> SyncEmployeeAsync(DeviceConnection c,DeviceUserRecord u,CancellationToken ct)=>Task.FromResult(Unsupported());
    public Task<DeviceDriverOperationResult> SyncCardAsync(DeviceConnection c,DeviceCardRecord card,CancellationToken ct)=>Task.FromResult(Unsupported());
}
