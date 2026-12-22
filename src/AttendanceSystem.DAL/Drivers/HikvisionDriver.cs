using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using AttendanceSystem.Application.DTOs.Devices;
using Microsoft.Extensions.Logging;

namespace AttendanceSystem.DAL.Drivers;

/// <summary>
/// Hikvision ISAPI driver (HTTP Digest/Basic). Implemented against documented ISAPI endpoints
/// (System/deviceInfo, AccessControl/AcsEvent, AccessControl/UserInfo, AccessControl/CardInfo,
/// AccessControl/Door/status, AccessControl/RemoteControl/door). Firmware behaviour is NOT verified against
/// physical hardware in this phase; capabilities are reported per driver build and every failure is returned
/// with an explicit code. TLS validation is never disabled.
/// </summary>
public sealed class HikvisionDriver : IDeviceDriver, IDisposable
{
    private readonly ILogger<HikvisionDriver> _logger;
    private readonly HttpMessageHandler? _handler;
    private HttpClient? _client;
    private bool _disposed;

    public HikvisionDriver(ILogger<HikvisionDriver> logger, HttpMessageHandler? handler = null)
    {
        _logger = logger;
        _handler = handler;
    }

    public string Brand => "hikvision";
    public bool SupportsCredentialEnrollment => false;

    public DeviceCapability Capabilities =>
        DeviceCapability.ConnectionTest | DeviceCapability.DeviceInfo | DeviceCapability.AttendanceEvents |
        DeviceCapability.DoorEvents | DeviceCapability.EmployeeSync | DeviceCapability.CardCredential |
        DeviceCapability.AccessScheduleSync | DeviceCapability.DoorControl | DeviceCapability.Health;

    // ------------------------------------------------------------------ connection and device info

    public async Task<DeviceConnectionCheck> TestConnectionAsync(DeviceConnection connection, CancellationToken cancellationToken)
    {
        var info = await GetInfoAsync(connection, cancellationToken);
        return new DeviceConnectionCheck(info.Succeeded, info.Message, null, info.Code);
    }

    public async Task<DeviceInfoResult> GetInfoAsync(DeviceConnection connection, CancellationToken cancellationToken)
    {
        if (!TryBuildUri(connection, "/ISAPI/System/deviceInfo", out var uri, out var validationError))
            return new DeviceInfoResult(false, validationError, DeviceErrorCode.InvalidCredentials, null);

        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        request.Headers.Accept.ParseAdd("application/xml");
        var (status, body, error) = await SendAsync(connection, request, cancellationToken);
        if (error is not null) return new DeviceInfoResult(false, error.Value.Message, error.Value.Code, null);
        if (status != HttpStatusCode.OK)
            return new DeviceInfoResult(false, $"Hikvision device info returned HTTP {(int)status}.", MapStatus(status), null);

        try
        {
            var document = ParseXml(body);
            var info = new DeviceInfoDto(
                Text(document, "manufacturer") ?? "Hikvision",
                Text(document, "model"),
                Text(document, "serialNumber"),
                Text(document, "firmwareVersion"),
                Text(document, "deviceType"),
                Text(document, "macAddress"),
                Text(document, "deviceName"));
            return new DeviceInfoResult(true, "Hikvision device responded successfully.", DeviceErrorCode.None, info);
        }
        catch (Exception exception) when (exception is System.Xml.XmlException or InvalidOperationException)
        {
            _logger.LogWarning("Hikvision device info response was not valid XML for {Host}:{Port}", connection.IpAddress, connection.Port);
            return new DeviceInfoResult(false, "Hikvision device info response could not be parsed.", DeviceErrorCode.InvalidResponse, null);
        }
    }

    // ------------------------------------------------------------------ events (attendance and access)

    public async Task<DevicePunchPullResult> PullPunchesAsync(DeviceConnection connection, DateTimeOffset since, CancellationToken cancellationToken)
    {
        var pull = await SearchEventsAsync(connection, since, cancellationToken);
        if (!pull.Succeeded)
            return new DevicePunchPullResult(false, pull.Message, Array.Empty<DevicePunch>(), false, pull.Code);

        var punches = new List<DevicePunch>(pull.Events.Count);
        foreach (var item in pull.Events)
        {
            if (!item.TryGetProperty("employeeNoString", out var codeElement) && !item.TryGetProperty("employeeNo", out codeElement))
                if (!item.TryGetProperty("cardNo", out codeElement)) continue;
            var code = codeElement.ValueKind == JsonValueKind.String ? codeElement.GetString() : codeElement.ToString();
            if (string.IsNullOrWhiteSpace(code)) continue;
            if (!TryReadEventTime(item, connection, out var time)) continue;

            var verify = FindString(item, "currentVerifyMode") ?? FindString(item, "currentVerifyType") ?? "unknown";
            var attendance = FindString(item, "attendanceStatus") ?? "unknown";
            var direction = attendance.Contains("checkIn", StringComparison.OrdinalIgnoreCase) ? "in"
                : attendance.Contains("checkOut", StringComparison.OrdinalIgnoreCase) ? "out" : "unknown";
            punches.Add(new DevicePunch(code!, time, NormalizeVerification(verify), direction, null,
                item.GetRawText(), FindString(item, "serialNo") ?? FindString(item, "eventId")));
        }

        return new DevicePunchPullResult(true, $"Hikvision returned {punches.Count} attendance events.", punches);
    }

    public async Task<DeviceEventPullResult> PullAccessEventsAsync(DeviceConnection connection, DateTimeOffset since, CancellationToken cancellationToken)
    {
        var pull = await SearchEventsAsync(connection, since, cancellationToken);
        if (!pull.Succeeded)
            return new DeviceEventPullResult(false, pull.Message, Array.Empty<DeviceAccessEvent>(), pull.Code, false);

        var events = new List<DeviceAccessEvent>(pull.Events.Count);
        foreach (var item in pull.Events)
        {
            if (!TryReadEventTime(item, connection, out var time)) continue;
            var code = FindString(item, "employeeNoString") ?? FindString(item, "employeeNo") ?? FindString(item, "cardNo");
            var classification = Classify(item);
            if (classification is null) continue; // unknown vendor sub-type: never assume "granted"
            var (result, reason) = classification.Value;
            var door = FindInt(item, "doorNo");
            events.Add(new DeviceAccessEvent(code ?? string.Empty, time, result, reason, door,
                FindString(item, "serialNo") ?? FindString(item, "eventId"), item.GetRawText()));
        }

        return new DeviceEventPullResult(true, $"Hikvision returned {events.Count} access events.", events, DeviceErrorCode.None, true);
    }

    private async Task<(bool Succeeded, string Message, DeviceErrorCode Code, List<JsonElement> Events)> SearchEventsAsync(
        DeviceConnection connection, DateTimeOffset since, CancellationToken cancellationToken)
    {
        if (!TryBuildUri(connection, "/ISAPI/AccessControl/AcsEvent?format=json", out var uri, out var validationError))
            return (false, validationError, DeviceErrorCode.InvalidCredentials, []);

        var events = new List<JsonElement>();
        var searchId = Guid.NewGuid().ToString("N");
        var position = 0;
        var total = int.MaxValue;
        const int pageSize = 30;
        const int hardLimit = 30_000;
        var deviceZone = ResolveDeviceZone(connection);

        while (position < total && position < hardLimit)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var request = new
            {
                AcsEventCond = new
                {
                    searchID = searchId,
                    searchResultPosition = position,
                    maxResults = pageSize,
                    major = 0,
                    minor = 0,
                    startTime = ToDeviceTime(since, deviceZone),
                    endTime = ToDeviceTime(DateTimeOffset.UtcNow, deviceZone)
                }
            };
            using var http = new HttpRequestMessage(HttpMethod.Post, uri)
            {
                Content = new StringContent(JsonSerializer.Serialize(request), Encoding.UTF8, "application/json")
            };
            var (status, body, error) = await SendAsync(connection, http, cancellationToken);
            if (error is not null) return (false, error.Value.Message, error.Value.Code, events);
            if (status != HttpStatusCode.OK)
                return (false, $"Hikvision event search returned HTTP {(int)status}.", MapStatus(status), events);

            try
            {
                using var document = JsonDocument.Parse(body);
                if (position == 0)
                    total = FindInt(document.RootElement, "totalMatches") ?? FindInt(document.RootElement, "numOfMatches") ?? 0;
                CollectEventRecords(document.RootElement, events);
            }
            catch (JsonException)
            {
                return (false, "Hikvision event response was not valid JSON.", DeviceErrorCode.InvalidResponse, events);
            }

            position += pageSize;
            if (total == 0 || body.Contains("\"numOfMatches\":0", StringComparison.Ordinal)) break;
        }

        return (true, string.Empty, DeviceErrorCode.None, events);
    }

    private static void CollectEventRecords(JsonElement element, List<JsonElement> output)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            var looksLikeEvent = (element.TryGetProperty("employeeNoString", out _) || element.TryGetProperty("cardNo", out _)
                || element.TryGetProperty("employeeNo", out _)) && (element.TryGetProperty("time", out _) || element.TryGetProperty("eventTime", out _));
            if (looksLikeEvent) output.Add(element.Clone());
            foreach (var property in element.EnumerateObject()) CollectEventRecords(property.Value, output);
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray()) CollectEventRecords(item, output);
        }
    }

    private (string Result, string? Reason)? Classify(JsonElement item)
    {
        var text = $"{FindString(item, "eventType")} {FindString(item, "subEventType")} {FindString(item, "result")} {FindString(item, "attendanceStatus")} {FindInt(item, "major")} {FindInt(item, "minor")}".ToLowerInvariant();
        if (text.Contains("forced")) return ("forced", "Door forced open");
        if (text.Contains("held") || text.Contains("unclosed")) return ("held_open", "Door held open");
        if (text.Contains("denied") || text.Contains("invalid") || text.Contains("fail")) return ("denied", FindString(item, "reason") ?? "Access denied by device");
        if (text.Contains("granted") || text.Contains("checkin") || text.Contains("checkout") || FindString(item, "cardNo") is not null)
            return ("granted", null);
        if (text.Contains("open")) return ("opened", null);
        if (text.Contains("close")) return ("closed", null);
        return null;
    }

    // ------------------------------------------------------------------ door control and status

    public async Task<DeviceDriverOperationResult> UnlockAsync(DeviceConnection connection, int doorIndex, int seconds, CancellationToken cancellationToken)
        => await RemoteDoorAsync(connection, doorIndex, "open", cancellationToken);

    public async Task<DeviceDriverOperationResult> LockAsync(DeviceConnection connection, int doorIndex, CancellationToken cancellationToken)
        => await RemoteDoorAsync(connection, doorIndex, "close", cancellationToken);

    private async Task<DeviceDriverOperationResult> RemoteDoorAsync(DeviceConnection connection, int doorIndex, string command, CancellationToken cancellationToken)
    {
        if (doorIndex < 0) return new DeviceDriverOperationResult(false, "Door index is invalid.", false, DeviceErrorCode.InvalidCredentials);
        if (!TryBuildUri(connection, $"/ISAPI/AccessControl/RemoteControl/door/{doorIndex}", out var uri, out var validationError))
            return new DeviceDriverOperationResult(false, validationError, false, DeviceErrorCode.InvalidCredentials);

        var payload = $"<RemoteControlDoor><cmd>{command}</cmd></RemoteControlDoor>";
        using var request = new HttpRequestMessage(HttpMethod.Put, uri) { Content = new StringContent(payload, Encoding.UTF8, "application/xml") };
        var (status, body, error) = await SendAsync(connection, request, cancellationToken);
        if (error is not null) return new DeviceDriverOperationResult(false, error.Value.Message, false, error.Value.Code);
        if (status != HttpStatusCode.OK)
            return new DeviceDriverOperationResult(false, $"Hikvision door command returned HTTP {(int)status}.", false, MapStatus(status));

        var accepted = body.Contains("ResponseStatus", StringComparison.OrdinalIgnoreCase)
            ? body.Contains("ok", StringComparison.OrdinalIgnoreCase) && !body.Contains("error", StringComparison.OrdinalIgnoreCase)
            : true;
        return accepted
            ? new DeviceDriverOperationResult(true, $"Hikvision door {command} accepted for door {doorIndex}.", true)
            : new DeviceDriverOperationResult(false, "Hikvision rejected the door command.", true, DeviceErrorCode.Rejected);
    }

    public async Task<DeviceDoorStatusResult> GetDoorStatusAsync(DeviceConnection connection, int doorIndex, CancellationToken cancellationToken)
    {
        if (!TryBuildUri(connection, "/ISAPI/AccessControl/Door/status?format=json", out var uri, out var validationError))
            return new DeviceDoorStatusResult(false, validationError, DeviceErrorCode.InvalidCredentials, null);
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        var (status, body, error) = await SendAsync(connection, request, cancellationToken);
        if (error is not null) return new DeviceDoorStatusResult(false, error.Value.Message, error.Value.Code, null);
        if (status != HttpStatusCode.OK)
            return new DeviceDoorStatusResult(false, $"Hikvision door status returned HTTP {(int)status}.", MapStatus(status), null);
        try
        {
            using var document = JsonDocument.Parse(body);
            return new DeviceDoorStatusResult(true, "Door status retrieved.", DeviceErrorCode.None, FindString(document.RootElement, "status") ?? FindString(document.RootElement, "doorStatus"));
        }
        catch (JsonException)
        {
            return new DeviceDoorStatusResult(false, "Hikvision door status response was not valid JSON.", DeviceErrorCode.InvalidResponse, null);
        }
    }

    // ------------------------------------------------------------------ employee and credential sync

    public Task<DeviceDriverOperationResult> SyncAsync(DeviceConnection connection, CancellationToken cancellationToken)
        => Task.FromResult(new DeviceDriverOperationResult(false,
            "Continuous synchronization is owned by the device sync worker; use the event pull operations.",
            false, DeviceErrorCode.UnsupportedOperation));

    public Task<DeviceEnrollmentResult> EnrollAsync(DeviceConnection connection, string employeeCode, string credentialType, CancellationToken cancellationToken)
        => Task.FromResult(new DeviceEnrollmentResult(false,
            "Device-side biometric enrollment over ISAPI is not implemented; enroll on the reader and synchronize the user record.",
            null, false, DeviceErrorCode.UnsupportedOperation));

    public async Task<DeviceDriverOperationResult> SyncEmployeeAsync(DeviceConnection connection, DeviceUserRecord user, CancellationToken cancellationToken)
    {
        if (!TryBuildUri(connection, "/ISAPI/AccessControl/UserInfo/Record?format=json", out var uri, out var validationError))
            return new DeviceDriverOperationResult(false, validationError, false, DeviceErrorCode.InvalidCredentials);

        var body = new
        {
            UserInfo = new
            {
                employeeNo = user.EmployeeCode,
                name = string.IsNullOrWhiteSpace(user.FullName) ? user.EmployeeCode : user.FullName,
                userType = "normal",
                Valid = new { enable = true, beginTime = "2024-01-01T00:00:00", endTime = "2037-12-31T23:59:59" },
                doorRight = user.DoorRight is { } right ? right.ToString(CultureInfo.InvariantCulture) : "1",
                RightPlan = Array.Empty<object>()
            }
        };
        using var request = new HttpRequestMessage(HttpMethod.Post, uri)
        {
            Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json")
        };
        var (status, responseBody, error) = await SendAsync(connection, request, cancellationToken);
        if (error is not null) return new DeviceDriverOperationResult(false, error.Value.Message, false, error.Value.Code);
        if (status == HttpStatusCode.Created || status == HttpStatusCode.OK)
            return new DeviceDriverOperationResult(true, "Employee record synchronized.", true);
        if (status == HttpStatusCode.Conflict || status == HttpStatusCode.BadRequest)
            return new DeviceDriverOperationResult(false, "Hikvision rejected the employee record (firmware may only allow one UserInfo per request).", true, DeviceErrorCode.Rejected);
        return new DeviceDriverOperationResult(false, $"Hikvision employee sync returned HTTP {(int)status}.", true, MapStatus(status));
    }

    public async Task<DeviceDriverOperationResult> SyncCardAsync(DeviceConnection connection, DeviceCardRecord card, CancellationToken cancellationToken)
    {
        if (!TryBuildUri(connection, "/ISAPI/AccessControl/CardInfo/Record?format=json", out var uri, out var validationError))
            return new DeviceDriverOperationResult(false, validationError, false, DeviceErrorCode.InvalidCredentials);
        var body = new { CardInfo = new { employeeNo = card.EmployeeCode, cardNo = card.CardNumber, cardType = "normalCard" } };
        using var request = new HttpRequestMessage(HttpMethod.Post, uri)
        {
            Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json")
        };
        var (status, _, error) = await SendAsync(connection, request, cancellationToken);
        if (error is not null) return new DeviceDriverOperationResult(false, error.Value.Message, false, error.Value.Code);
        if (status == HttpStatusCode.Created || status == HttpStatusCode.OK)
            return new DeviceDriverOperationResult(true, "Card credential synchronized.", true);
        return new DeviceDriverOperationResult(false, $"Hikvision card sync returned HTTP {(int)status}.", true, MapStatus(status));
    }

    public Task<DeviceDriverOperationResult> SyncEmployeeAccessAsync(DeviceConnection connection, string employeeCode, Guid? accessLevelId, CancellationToken cancellationToken)
        => SyncEmployeeAsync(connection, new DeviceUserRecord(employeeCode, employeeCode), cancellationToken);

    // ------------------------------------------------------------------ helpers

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _client?.Dispose();
        _handler?.Dispose();
    }

    private HttpClient Client(DeviceConnection connection)
    {
        if (_client is not null) return _client;
        var handler = _handler ?? new HttpClientHandler();
        if (handler is HttpClientHandler httpHandler)
        {
            httpHandler.AllowAutoRedirect = false; // keep TLS validation enabled; never bypass certificates
            if (!string.IsNullOrEmpty(connection.Username))
            {
                var scheme = Scheme(connection);
                var baseUri = new UriBuilder(scheme, connection.IpAddress, connection.Port, "/").Uri;
                var credentials = new CredentialCache();
                var networkCredential = new NetworkCredential(connection.Username, connection.Password ?? string.Empty);
                credentials.Add(baseUri, "Digest", networkCredential);
                credentials.Add(baseUri, "Basic", networkCredential);
                httpHandler.Credentials = credentials;
                httpHandler.PreAuthenticate = false; // digest needs the challenge round-trip
            }
        }
        _client = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        return _client;
    }

    private async Task<(HttpStatusCode Status, string Body, (DeviceErrorCode Code, string Message)? Error)> SendAsync(
        DeviceConnection connection, HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var timeoutSeconds = Math.Clamp(connection.TimeoutSeconds <= 0 ? 5 : connection.TimeoutSeconds, 1, 120);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));
        try
        {
            using var response = await Client(connection).SendAsync(request, HttpCompletionOption.ResponseContentRead, timeout.Token);
            var body = await response.Content.ReadAsStringAsync(timeout.Token);
            return (response.StatusCode, body, null);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning("Hikvision request to {Host}:{Port} timed out after {Timeout}s", connection.IpAddress, connection.Port, timeoutSeconds);
            return (HttpStatusCode.RequestTimeout, string.Empty, (DeviceErrorCode.Timeout, $"Hikvision device timed out after {timeoutSeconds} seconds."));
        }
        catch (HttpRequestException exception)
        {
            _logger.LogWarning("Hikvision request to {Host}:{Port} failed: {Reason}", connection.IpAddress, connection.Port, exception.HttpRequestError);
            return (HttpStatusCode.ServiceUnavailable, string.Empty, (DeviceErrorCode.NetworkUnreachable, "Hikvision device could not be reached."));
        }
    }

    private static DeviceErrorCode MapStatus(HttpStatusCode status) => status switch
    {
        HttpStatusCode.Unauthorized => DeviceErrorCode.AuthenticationFailed,
        HttpStatusCode.Forbidden => DeviceErrorCode.Forbidden,
        HttpStatusCode.RequestTimeout or HttpStatusCode.GatewayTimeout => DeviceErrorCode.Timeout,
        HttpStatusCode.ServiceUnavailable => DeviceErrorCode.NetworkUnreachable,
        _ => DeviceErrorCode.InvalidResponse
    };

    private static string Scheme(DeviceConnection connection) => connection.Protocol.Contains("https", StringComparison.OrdinalIgnoreCase) ? Uri.UriSchemeHttps : Uri.UriSchemeHttp;

    internal static bool TryBuildUri(DeviceConnection connection, string path, out Uri uri, out string error)
    {
        uri = default!;
        error = string.Empty;
        if (connection.Port is < 1 or > 65535) { error = "Device port is invalid."; return false; }
        if (string.IsNullOrWhiteSpace(connection.IpAddress)) { error = "Device address is missing."; return false; }
        var scheme = Scheme(connection);
        if (IPAddress.TryParse(connection.IpAddress, out var address))
        {
            uri = new UriBuilder(scheme, address.ToString(), connection.Port, path).Uri;
            return true;
        }
        if (!Uri.TryCreate($"{scheme}://{connection.IpAddress}:{connection.Port}{path}", UriKind.Absolute, out var built))
        {
            error = "Device hostname is invalid.";
            return false;
        }
        uri = built;
        return true;
    }

    private static TimeZoneInfo ResolveDeviceZone(DeviceConnection connection)
    {
        var configured = connection.TimeZone;
        if (string.IsNullOrWhiteSpace(configured)) return TimeZoneInfo.Utc;
        try { return TimeZoneInfo.FindSystemTimeZoneById(configured.Trim()); }
        catch (Exception exception) when (exception is TimeZoneNotFoundException or InvalidTimeZoneException) { return TimeZoneInfo.Utc; }
    }

    private static string ToDeviceTime(DateTimeOffset value, TimeZoneInfo zone)
        => TimeZoneInfo.ConvertTime(value, zone).ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture);

    internal static bool TryReadEventTime(JsonElement item, DeviceConnection connection, out DateTimeOffset time)
    {
        time = default;
        var text = FindString(item, "time") ?? FindString(item, "eventTime");
        if (string.IsNullOrWhiteSpace(text)) return false;
        text = text.Trim();

        if (HasUtcOffset(text))
            return DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out time)
                && (time = time.ToUniversalTime()) == time;

        // ISAPI can return a bare device-local time; interpret it in the configured device time zone.
        if (!DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out var local)) return false;
        var zone = ResolveDeviceZone(connection);
        var utc = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), zone);
        time = new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc));
        return true;
    }

    private static bool HasUtcOffset(string text)
    {
        if (text.EndsWith('Z') || text.EndsWith('z')) return true;
        var timeStart = text.IndexOf('T');
        return timeStart >= 0 && text.Length >= timeStart + 9 && (text[^6] == '+' || text[^6] == '-');
    }

    internal static string? FindString(JsonElement element, string name)
    {
        if (element.ValueKind != JsonValueKind.Object) return null;
        foreach (var property in element.EnumerateObject())
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
                return property.Value.ValueKind switch
                {
                    JsonValueKind.String => property.Value.GetString(),
                    JsonValueKind.Number => property.Value.GetRawText(),
                    _ => null
                };
        return null;
    }

    internal static int? FindInt(JsonElement element, string name)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
                if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    if (property.Value.ValueKind == JsonValueKind.Number && property.Value.TryGetInt32(out var value)) return value;
                    if (property.Value.ValueKind == JsonValueKind.String && int.TryParse(property.Value.GetString(), out var parsed)) return parsed;
                }
            foreach (var property in element.EnumerateObject())
                if (property.Value.ValueKind is JsonValueKind.Object or JsonValueKind.Array && FindInt(property.Value, name) is int nested) return nested;
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
                if (FindInt(item, name) is int nested) return nested;
        }
        return null;
    }

    private static XDocument ParseXml(string body)
    {
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = 2_000_000
        };
        using var reader = XmlReader.Create(new StringReader(body), settings);
        return XDocument.Load(reader, LoadOptions.None);
    }

    private static string? Text(XDocument document, string name)
        => document.Descendants().FirstOrDefault(x => string.Equals(x.Name.LocalName, name, StringComparison.OrdinalIgnoreCase))?.Value.Trim();

    private static string NormalizeVerification(string value)
    {
        if (value.Contains("finger", StringComparison.OrdinalIgnoreCase)) return "fingerprint";
        if (value.Contains("face", StringComparison.OrdinalIgnoreCase)) return "face";
        if (value.Contains("card", StringComparison.OrdinalIgnoreCase)) return "card";
        if (value.Contains("password", StringComparison.OrdinalIgnoreCase) || value.Contains("pin", StringComparison.OrdinalIgnoreCase)) return "pin";
        return "unknown";
    }
}
