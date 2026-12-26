using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using AttendanceSystem.Application.DTOs.Devices;
using AttendanceSystem.Application.Services;
using AttendanceSystem.Application.Security;
using AttendanceSystem.DAL;
using AttendanceSystem.Infrastructure.Persistence;
using AttendanceSystem.Infrastructure.Services;
using AttendanceSystem.Realtime.Events;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace AttendanceSystem.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/v1/device-control")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class DeviceControlController(AppDbContext db, IDeviceService devices, IDeviceDriverFactory factory) : ControllerBase
{
    [HttpGet("dashboard"), Authorize(Policy = PermissionPolicies.DeviceRead)]
    public async Task<IActionResult> GetDashboard(CancellationToken ct)
    {
        var fleet = await db.Devices.AsNoTracking().ToListAsync(ct);
        var active = await DeviceFleetOperation.ActiveKeysAsync(db, ct, synchronization: true);
        var now = DateTimeOffset.UtcNow;
        var today = new DateTimeOffset(now.UtcDateTime.Date, TimeSpan.Zero);
        var runs = db.DeviceSyncRuns.AsNoTracking();
        var pending = await runs.Where(x => x.CompletedAt == null && x.Stage != "interrupted").ToListAsync(ct);
        var statuses = fleet.GroupBy(FleetHealth.Status).ToDictionary(x => x.Key, x => x.Count());
        int Count(string key) => statuses.GetValueOrDefault(key);
        return Pascal(new
        {
            TotalDevices = fleet.Count, OnlineDevices = Count("online"), OfflineDevices = Count("offline"),
            ErrorDevices = Count("degraded"), AuthenticationFailedDevices = Count("auth-failed"), DisabledDevices = Count("disabled"),
            ReconnectingDevices = fleet.Count(x => x.IsEnabled && x.NextAttemptAt != null),
            RequiringAttention = Count("offline") + Count("degraded") + Count("auth-failed"),
            ActiveSyncs = pending.Count(x => active.Contains(DeviceFleetOperation.Key(x.DeviceId))),
            InterruptedSyncs = pending.Count(x => !active.Contains(DeviceFleetOperation.Key(x.DeviceId))),
            PendingSyncs = fleet.Count(x => x.IsEnabled && x.ScheduledSyncEnabled && !active.Contains(DeviceFleetOperation.Key(x.Id)) &&
                (x.NextAttemptAt == null || x.NextAttemptAt <= now) && (x.LastAttemptAt == null || x.LastAttemptAt.Value.AddSeconds(Math.Clamp(x.SyncIntervalSeconds, 1, 3600)) <= now)),
            PendingRecovery = fleet.Count(x => x.IsEnabled && x.ScheduledSyncEnabled && x.NextAttemptAt != null),
            SyncToday = await runs.CountAsync(x => x.Stage == "completed" && x.CompletedAt >= today, ct),
            FailedSyncsWeek = await runs.CountAsync(x => x.Stage == "failed" && x.CompletedAt >= now.AddDays(-7), ct),
            QuarantinedToday = await db.UnmatchedDeviceEvents.CountAsync(x => x.ReceivedAt >= today, ct),
            LastConnection = fleet.Select(x => x.LastConnectedAt).DefaultIfEmpty().Max(),
            LastAttendanceSync = fleet.Select(x => x.LastAttendanceSyncAt).DefaultIfEmpty().Max(),
            VendorDistribution = fleet.GroupBy(x => x.Brand).Select(g => new { Name = g.Key, Count = g.Count() }),
            ProtocolDistribution = fleet.GroupBy(x => x.Protocol).Select(g => new { Name = g.Key, Count = g.Count() }),
            RecentErrors = fleet.Where(x => x.LastErrorCode != null).OrderByDescending(x => x.LastAttemptAt ?? DateTimeOffset.MinValue).Take(8)
                .Select(x => new { x.Id, x.Name, Code = x.LastErrorCode, Recovery = FleetHealth.Recovery(FleetHealth.Error(x), x.Brand) }),
            LastUpdated = now
        });
    }

    [HttpGet("devices"), Authorize(Policy = PermissionPolicies.DeviceRead)]
    public async Task<IActionResult> GetDevices([FromQuery, Range(1, int.MaxValue)] int page = 1,
        [FromQuery, Range(1, 100)] int pageSize = 25, [FromQuery, StringLength(50)] string? brand = null,
        [FromQuery, StringLength(20)] string? status = null, [FromQuery, StringLength(50)] string? protocol = null,
        [FromQuery, StringLength(100)] string? search = null, CancellationToken ct = default)
    {
        var query = db.Devices.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(brand)) query = query.Where(x => x.Brand == brand.Trim().ToLowerInvariant());
        if (!string.IsNullOrWhiteSpace(protocol)) query = query.Where(x => x.Protocol == protocol.Trim().ToLowerInvariant());
        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = $"%{search.Trim()}%";
            query = query.Where(x => EF.Functions.ILike(x.Name, pattern) || EF.Functions.ILike(x.Model ?? "", pattern)
                || EF.Functions.ILike(x.SerialNumber ?? "", pattern) || EF.Functions.ILike(x.IpAddress, pattern));
        }
        var fleet = await query.OrderBy(x => x.Name).ThenBy(x => x.Id).ToListAsync(ct);
        var filtered = fleet.Where(x => string.IsNullOrEmpty(status) || FleetHealth.Status(x) == status).ToList();
        var active = await DeviceFleetOperation.ActiveKeysAsync(db, ct);
        var syncing = await DeviceFleetOperation.ActiveKeysAsync(db, ct, synchronization: true);
        var runs = await db.DeviceSyncRuns.AsNoTracking().Where(x => x.CompletedAt == null && x.Stage != "interrupted").ToListAsync(ct);
        var items = filtered.Skip((int)Math.Min((long)(page - 1) * pageSize, int.MaxValue)).Take(pageSize)
            .Select(x => Row(x, active, syncing, runs));
        return Pascal(new { items, total = filtered.Count, page, pageSize });
    }

    private object Row(AppDevice x, HashSet<int> active, HashSet<int> syncing, IEnumerable<AppDeviceSyncRun> runs)
    {
        var busy = active.Contains(DeviceFleetOperation.Key(x.Id));
        var current = runs.Where(r => r.DeviceId == x.Id).OrderByDescending(r => r.StartedAt).FirstOrDefault();
        var capability = DeviceCapability.None;
        if (factory.IsKnownBrand(x.Brand))
        {
            IDeviceDriver? driver = null;
            try { driver = factory.Create(x.Brand); capability = driver.Capabilities; }
            catch (NotSupportedException) { }
            finally { (driver as IDisposable)?.Dispose(); }
        }
        var code = FleetHealth.Error(x);
        return new
        {
            x.Id, x.Name, x.Brand, x.Model, x.SerialNumber, x.IpAddress, x.Port, x.Protocol, x.IsEnabled,
            Status = FleetHealth.Status(x), x.TimeZone, x.TimeoutSeconds, x.SyncIntervalSeconds, x.ScheduledSyncEnabled,
            x.LastSeenAt, x.LastConnectedAt, x.LastSyncAt, x.LastAttendanceSyncAt, x.LastAttemptAt, x.ConnectionLatencyMs, x.FirmwareVersion,
            LastError = code == DeviceErrorCode.None ? null : FleetHealth.Recovery(code, x.Brand), LastErrorCode = x.LastErrorCode,
            x.ConsecutiveFailures, x.NextAttemptAt, Capabilities = capability.ToString(),
            CredentialsEncrypted = x.CredentialsEncrypted != null, MiddlewareDependent = FleetHealth.IsMiddleware(x.Brand),
            CanTest = capability.HasFlag(DeviceCapability.ConnectionTest),
            CanSync = capability.HasFlag(DeviceCapability.AttendanceEvents) || capability.HasFlag(DeviceCapability.DoorEvents),
            NetworkReachability = code is DeviceErrorCode.NetworkUnreachable or DeviceErrorCode.Timeout ? "Endpoint unreachable / timed out" :
                x.LastConnectedAt != null ? "Previously reachable" : "Not verified",
            ProtocolConnectivity = code is DeviceErrorCode.UnsupportedOperation or DeviceErrorCode.InvalidResponse or DeviceErrorCode.IncompatibleFirmware ? "Protocol error / unsupported" :
                FleetHealth.Status(x) == "online" ? "Verified communication" : "Not currently verified",
            Authentication = code is DeviceErrorCode.AuthenticationFailed or DeviceErrorCode.InvalidCredentials or DeviceErrorCode.Forbidden ? "Authentication or permission failed" : "No current authentication failure recorded",
            MiddlewareStatus = !FleetHealth.IsMiddleware(x.Brand) ? "Not required" : code is DeviceErrorCode.NetworkUnreachable or DeviceErrorCode.Timeout ? "Endpoint unavailable" :
                FleetHealth.Status(x) == "online" ? "Communicated successfully" : "Not verified",
            ActiveRunId = current != null && syncing.Contains(DeviceFleetOperation.Key(x.Id)) ? (Guid?)current.Id : null,
            CancelRequested = current?.CancelRequestedAt != null,
            Busy = busy, SyncStage = current == null ? null : syncing.Contains(DeviceFleetOperation.Key(x.Id)) ? current.Stage : "interrupted",
            CheckpointPresent = x.SyncCursor != null
        };
    }

    [HttpGet("devices/{id:guid}"), Authorize(Policy = PermissionPolicies.DeviceRead)]
    public async Task<IActionResult> GetDevice(Guid id, CancellationToken ct)
    {
        var device = await db.Devices.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct);
        if (device is null) return NotFound();
        var active = await DeviceFleetOperation.ActiveKeysAsync(db, ct);
        var syncing = await DeviceFleetOperation.ActiveKeysAsync(db, ct, synchronization: true);
        var runs = await db.DeviceSyncRuns.AsNoTracking().Where(x => x.DeviceId == id).OrderByDescending(x => x.StartedAt).Take(20).ToListAsync(ct);
        var probes = await db.AuditLogs.AsNoTracking().Where(x => x.EntityId == id && (x.Action == "device.connection.test" || x.Action == "device.diagnostics" || x.Action == "device.connect" || x.Action == "device.reconnect"))
            .OrderByDescending(x => x.CreatedAt).Take(20).ToListAsync(ct);
        return Pascal(new { Device = Row(device, active, syncing, runs.Where(x => x.CompletedAt == null && x.Stage != "interrupted")),
            SyncHistory = runs.Select(x => History(x, syncing)), HealthHistory = probes.Select(x => new { x.Id, x.Action, x.CreatedAt, Outcome = ProbeOutcome(x.DetailsJson) }) });
    }

    private static string ProbeOutcome(string? json)
    {
        try
        {
            using var document = JsonDocument.Parse(json ?? "{}");
            var root = document.RootElement;
            if (root.TryGetProperty("Code", out var code) && code.ValueKind == JsonValueKind.Number && code.TryGetInt32(out var number) && Enum.IsDefined(typeof(DeviceErrorCode), number))
                return ((DeviceErrorCode)number).ToString();
        }
        catch (JsonException) { }
        return "Outcome unavailable";
    }

    [HttpGet("devices/{id:guid}/diagnostic-export"), Authorize(Policy = "AdminOnly")]
    public async Task<IActionResult> Export(Guid id, CancellationToken ct)
    {
        var device = await db.Devices.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct);
        if (device is null) return NotFound();
        // Strict allowlist: no credential blob, cursor, serial number, employee data or vendor payload.
        return Pascal(new { device.Id, device.Name, device.Brand, device.Model, device.FirmwareVersion, device.Protocol,
            Status = FleetHealth.Status(device), device.LastConnectedAt, device.LastAttendanceSyncAt, device.ConnectionLatencyMs,
            device.ConsecutiveFailures, device.NextAttemptAt, Code = device.LastErrorCode,
            Recovery = FleetHealth.Recovery(FleetHealth.Error(device), device.Brand), MiddlewareDependent = FleetHealth.IsMiddleware(device.Brand) });
    }

    [HttpGet("sync-history"), Authorize(Policy = PermissionPolicies.DeviceRead)]
    public async Task<IActionResult> GetSyncHistory([FromQuery, Range(1, int.MaxValue)] int page = 1,
        [FromQuery, Range(1, 100)] int pageSize = 25, [FromQuery] bool? succeeded = null, CancellationToken ct = default)
    {
        var query = db.DeviceSyncRuns.AsNoTracking();
        if (succeeded.HasValue) query = query.Where(x => x.Stage == (succeeded.Value ? "completed" : "failed"));
        var total = await query.CountAsync(ct);
        var runs = await query.OrderByDescending(x => x.StartedAt).ThenBy(x => x.Id)
            .Skip((int)Math.Min((long)(page - 1) * pageSize, int.MaxValue)).Take(pageSize).ToListAsync(ct);
        var active = await DeviceFleetOperation.ActiveKeysAsync(db, ct, synchronization: true);
        var ids = runs.Select(x => x.DeviceId).Distinct().ToArray();
        var names = await db.Devices.Where(x => ids.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Name, ct);
        return Pascal(new { items = runs.Select(x => History(x, active, names.GetValueOrDefault(x.DeviceId))), total, page, pageSize });
    }

    [HttpGet("legacy-sync-history"), Authorize(Policy = PermissionPolicies.DeviceRead)]
    public async Task<IActionResult> LegacyHistory([FromQuery, Range(1, int.MaxValue)] int page = 1,
        [FromQuery, Range(1, 100)] int pageSize = 25, CancellationToken ct = default)
    {
        var first = await db.DeviceSyncRuns.Select(x => (DateTimeOffset?)x.StartedAt).MinAsync(ct);
        var query = db.OutboxEvents.AsNoTracking().Where(x => x.EventType == "DeviceSynchronizationCompleted");
        if (first.HasValue) query = query.Where(x => x.CreatedAt < first.Value);
        var events = await query.OrderByDescending(x => x.CreatedAt).Take(5000).ToListAsync(ct);
        var rows = new List<object>();
        foreach (var item in events)
        {
            try
            {
                var value = JsonSerializer.Deserialize<DeviceSynchronizationCompletedEvent>(item.Payload, new JsonSerializerOptions(JsonSerializerDefaults.Web));
                if (value is null) continue;
                rows.Add(new { item.Id, value.DeviceId, value.DeviceName, Stage = value.Succeeded ? "completed" : "failed", Code = "Legacy outcome",
                    AttendanceStored = (int?)null, AccessStored = (int?)null, value.StartedAt, value.CompletedAt,
                    DurationMs = value.StartedAt is { } start ? (long?)(value.CompletedAt - start).TotalMilliseconds : null });
            }
            catch (JsonException) { }
        }
        return Pascal(new { items = rows.Skip((int)Math.Min((long)(page - 1) * pageSize, int.MaxValue)).Take(pageSize), total = rows.Count });
    }

    private static object History(AppDeviceSyncRun x, HashSet<int> active, string? name = null) => new
    {
        x.Id, x.DeviceId, DeviceName = name, Succeeded = x.Stage == "completed", x.Code,
        Stage = x.CompletedAt == null && !active.Contains(DeviceFleetOperation.Key(x.DeviceId)) ? "interrupted" : x.Stage,
        x.AttendanceStored, x.AccessStored, x.StartedAt, x.CompletedAt, x.CancelRequestedAt,
        DurationMs = x.CompletedAt is { } completed ? (long?)(completed - x.StartedAt).TotalMilliseconds : null
    };

    [HttpPost("devices/{id:guid}/sync"), Authorize(Policy = PermissionPolicies.DevicesSync)]
    public async Task<IActionResult> SyncNow(Guid id, CancellationToken ct)
    {
        var result = await devices.SyncNowAsync(id, ct);
        return result.IsSuccess ? Pascal(result.Value) : Fail(result.Error, result.ErrorCode);
    }

    [HttpPost("devices/{id:guid}/sync-runs/{runId:guid}/cancel"), Authorize(Policy = PermissionPolicies.DevicesSync)]
    public async Task<IActionResult> Cancel(Guid id, Guid runId, CancellationToken ct)
    {
        var active = await DeviceFleetOperation.ActiveKeysAsync(db, ct, synchronization: true);
        if (!active.Contains(DeviceFleetOperation.Key(id))) return Conflict(new ProblemDetails { Title = "No active synchronization" });
        var now = DateTimeOffset.UtcNow;
        // A cancellation request is not a successful cancellation until the worker records the outcome.
        var query = db.DeviceSyncRuns.Where(x => x.Id == runId && x.DeviceId == id && x.CompletedAt == null && x.Stage != "interrupted");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var changed = await query.Where(x => x.CancelRequestedAt == null).ExecuteUpdateAsync(s => s.SetProperty(x => x.CancelRequestedAt, now), ct);
        if (changed == 0)
        {
            if (!await query.AnyAsync(ct)) return Conflict(new ProblemDetails { Title = "Synchronization already ended" });
        }
        else
        {
            db.AuditLogs.Add(new AppAuditLog { Id = Guid.NewGuid(), Action = "device.sync.cancel.request",
                UserId = Guid.TryParse(User.FindFirst("sub")?.Value, out var user) ? user : null,
                EntityType = "Device", EntityId = id, CreatedAt = DateTime.UtcNow });
            await db.SaveChangesAsync(ct);
        }
        await tx.CommitAsync(ct);
        return Accepted(new { message = "Cancellation requested. Previously stored records are retained." });
    }

    [HttpPost("devices/{id:guid}/test"), Authorize(Policy = "AdminOnly")]
    public async Task<IActionResult> Test(Guid id, CancellationToken ct)
    {
        var result = await devices.TestConnectionAsync(id, ct);
        return result.IsSuccess ? Pascal(result.Value) : Fail(result.Error, result.ErrorCode);
    }

    [HttpPost("devices/{id:guid}/connect"), Authorize(Policy = "AdminOnly")]
    public async Task<IActionResult> Connect(Guid id, CancellationToken ct)
    {
        var result = await devices.ConnectAsync(id, ct);
        return result.IsSuccess ? Pascal(result.Value) : Fail(result.Error, result.ErrorCode);
    }

    [HttpPost("devices/{id:guid}/reconnect"), Authorize(Policy = "AdminOnly")]
    public async Task<IActionResult> Reconnect(Guid id, CancellationToken ct)
    {
        var result = await devices.ReconnectAsync(id, ct);
        return result.IsSuccess ? Pascal(result.Value) : Fail(result.Error, result.ErrorCode);
    }

    [HttpPost("devices/{id:guid}/pause"), HttpPost("devices/{id:guid}/disconnect"), Authorize(Policy = "AdminOnly")]
    public async Task<IActionResult> Pause(Guid id, CancellationToken ct) => await SetEnabled(id, false, ct);

    [HttpPost("devices/{id:guid}/resume"), Authorize(Policy = "AdminOnly")]
    public async Task<IActionResult> Resume(Guid id, CancellationToken ct) => await SetEnabled(id, true, ct);

    private async Task<IActionResult> SetEnabled(Guid id, bool enabled, CancellationToken ct)
    {
        var result = await devices.SetEnabledAsync(id, enabled, ct);
        return result.IsSuccess ? Pascal(result.Value) : Fail(result.Error, result.ErrorCode);
    }

    [HttpPut("devices/{id:guid}/schedule"), Authorize(Policy = PermissionPolicies.DevicesSync)]
    public async Task<IActionResult> Schedule(Guid id, SetDeviceScheduleRequest request, CancellationToken ct)
    {
        var result = await devices.SetScheduleAsync(id, request.Enabled, request.IntervalSeconds, ct);
        return result.IsSuccess ? Pascal(result.Value) : Fail(result.Error, result.ErrorCode);
    }

    [HttpGet("supported-protocols"), Authorize(Policy = PermissionPolicies.DeviceRead)]
    public IActionResult GetSupportedProtocols()
    {
        var adapters = new[] { ("zkteco", "ZKTeco TCP", "Direct LAN"), ("hikvision", "Hikvision ISAPI", "Direct LAN"),
            ("dahua", "Dahua CGI", "Direct LAN; access-only"), ("anviz-local", "Anviz Local API", "Local HTTPS middleware"),
            ("suprema-biostar2", "Suprema BioStar 2", "Local HTTPS middleware; access-only") };
        return Pascal(adapters.Select(x =>
        {
            var driver = factory.Create(x.Item1);
            try { return new { Id = x.Item1, Name = x.Item2, Description = x.Item3 + "; model/firmware verification required.", Capabilities = driver.Capabilities.ToString().Split(", ") }; }
            finally { (driver as IDisposable)?.Dispose(); }
        }).ToArray());
    }

    private IActionResult Pascal(object? value) => new JsonResult(value, new JsonSerializerOptions(JsonSerializerDefaults.Web) { PropertyNamingPolicy = null });
    private IActionResult Fail(string? error, string? code) => StatusCode(code switch
    {
        "NOT_FOUND" => 404, "DUPLICATE_DEVICE" or "IN_USE" or "INVALID_CREDENTIALS" => 409,
        "UNSUPPORTED_BRAND" or "UNSUPPORTED_CAPABILITY" => 422, "LICENSE_RESTRICTED" => 402, _ => 400
    }, new ProblemDetails { Title = code ?? "Device operation failed", Detail = error });
}
