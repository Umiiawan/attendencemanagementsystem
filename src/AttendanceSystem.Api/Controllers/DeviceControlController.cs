using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using AttendanceSystem.Application.DTOs.Devices;
using AttendanceSystem.Application.Services;
using AttendanceSystem.Infrastructure.Persistence;
using AttendanceSystem.Infrastructure.Security;
using AttendanceSystem.Realtime.Events;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace AttendanceSystem.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/v1/device-control")]
public sealed class DeviceControlController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly IDeviceService _devices;

    public DeviceControlController(AppDbContext db, IDeviceService devices)
    {
        _db = db;
        _devices = devices;
    }

    [HttpGet("dashboard")]
    public async Task<IActionResult> GetDashboard(CancellationToken cancellationToken)
    {
        var devices = await _db.Devices.AsNoTracking().ToListAsync(cancellationToken);

        var now = DateTimeOffset.UtcNow;
        var todayStart = new DateTimeOffset(now.UtcDateTime.Date, TimeSpan.Zero);
        var weekAgo = now.AddDays(-7);

        // Use existing OutboxEvents for sync activity approximation
        var syncHistoryToday = await _db.OutboxEvents
            .Where(x => x.EventType == "DeviceStatusChanged" && x.CreatedAt >= todayStart)
            .CountAsync(cancellationToken);

        var failedSyncs = await _db.OutboxEvents
            .Where(x => x.EventType == "DeviceError" && x.CreatedAt >= weekAgo)
            .CountAsync(cancellationToken);

        var quarantined = await _db.AttendanceLogs
            .Where(x => !x.IsProcessed && x.CreatedAt >= todayStart)
            .CountAsync(cancellationToken);

        var online = devices.Count(x => x.Status == "online");
        var offline = devices.Count(x => x.Status == "offline");
        var error = devices.Count(x => x.Status == "error");
        var disabled = devices.Count(x => x.Status == "disabled");

        // Reconnecting is devices with recent failures but not disabled
        var reconnecting = devices.Count(x => x.Status == "error" && x.NextAttemptAt != null && x.NextAttemptAt <= now.AddMinutes(5));

        var dashboard = new
        {
            TotalDevices = devices.Count,
            OnlineDevices = online,
            OfflineDevices = offline,
            ReconnectingDevices = reconnecting,
            ErrorDevices = error,
            DisabledDevices = disabled,
            RequiringAttention = error + reconnecting,
            SyncToday = syncHistoryToday,
            FailedSyncsWeek = failedSyncs,
            QuarantinedToday = quarantined,
            LastUpdated = now
        };

        return Pascal(dashboard);
    }

    [HttpGet("devices")]
    public async Task<IActionResult> GetDevices(
        [FromQuery, Range(1, int.MaxValue)] int page = 1,
        [FromQuery, Range(1, 100)] int pageSize = 25,
        [FromQuery, StringLength(50)] string? brand = null,
        [FromQuery, StringLength(20)] string? status = null,
        [FromQuery, StringLength(50)] string? protocol = null,
        [FromQuery, StringLength(100)] string? search = null,
        CancellationToken cancellationToken = default)
    {
        var query = _db.Devices.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(brand))
            query = query.Where(x => x.Brand == brand.Trim().ToLowerInvariant());

        if (!string.IsNullOrWhiteSpace(status))
            query = query.Where(x => x.Status == status.Trim().ToLowerInvariant());

        if (!string.IsNullOrWhiteSpace(protocol))
            query = query.Where(x => x.Protocol == protocol.Trim().ToLowerInvariant());

        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = $"%{search.Trim()}%";
            query = query.Where(x => EF.Functions.ILike(x.Name, pattern)
                || EF.Functions.ILike(x.Brand, pattern)
                || EF.Functions.ILike(x.Model ?? string.Empty, pattern)
                || EF.Functions.ILike(x.SerialNumber ?? string.Empty, pattern)
                || EF.Functions.ILike(x.IpAddress, pattern));
        }

        var total = await query.CountAsync(cancellationToken);
        var items = await query.OrderBy(x => x.Name).ThenBy(x => x.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(x => new
            {
                x.Id,
                x.Name,
                x.Brand,
                x.Model,
                x.SerialNumber,
                x.IpAddress,
                x.Port,
                x.Protocol,
                x.Status,
                x.IsEnabled,
                x.TimeZone,
                x.SyncIntervalSeconds,
                x.LastSeenAt,
                x.LastSyncAt,
                x.LastError,
                x.ConsecutiveFailures,
                x.NextAttemptAt,
                x.Capabilities,
                x.CredentialsEncrypted
            })
            .ToListAsync(cancellationToken);

        return Pascal(new { items, total, page, pageSize });
    }

    [HttpGet("devices/{id:guid}")]
    public async Task<IActionResult> GetDevice(Guid id, CancellationToken cancellationToken)
    {
        var device = await _db.Devices.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (device is null) return NotFound();

        var doorEvents = await _db.DoorEvents
            .Where(x => x.DeviceId == id)
            .OrderByDescending(x => x.EventTime)
            .Take(50)
            .Select(x => new
            {
                x.Id,
                x.DeviceId,
                x.EmployeeId,
                x.DoorId,
                x.Result,
                x.Reason,
                x.EventTime,
                x.Direction,
                x.VendorEventId
            })
            .ToListAsync(cancellationToken);

        return Pascal(new
        {
            Device = new
            {
                device.Id,
                device.Name,
                device.Brand,
                device.Model,
                device.SerialNumber,
                device.IpAddress,
                device.Port,
                device.Protocol,
                device.Status,
                device.IsEnabled,
                device.TimeZone,
                device.TimeoutSeconds,
                device.SyncIntervalSeconds,
                device.Capabilities,
                device.LastSeenAt,
                device.LastSyncAt,
                device.LastError,
                device.ConsecutiveFailures,
                device.NextAttemptAt,
                device.SyncCursor,
                device.CredentialsEncrypted
            },
            DoorEvents = doorEvents
        });
    }

    [HttpGet("sync-history")]
    public async Task<IActionResult> GetSyncHistory(
        [FromQuery, Range(1, int.MaxValue)] int page = 1,
        [FromQuery, Range(1, 100)] int pageSize = 25,
        [FromQuery] bool? succeeded = null,
        CancellationToken cancellationToken = default)
    {
        var events = await _db.OutboxEvents.AsNoTracking()
            .Where(x => x.EventType == "DeviceSynchronizationCompleted")
            .OrderByDescending(x => x.CreatedAt)
            .Take(5000)
            .ToListAsync(cancellationToken);
        var logs = new List<object>();
        foreach (var item in events)
        {
            DeviceSynchronizationCompletedEvent? payload;
            try { payload = JsonSerializer.Deserialize<DeviceSynchronizationCompletedEvent>(item.Payload, new JsonSerializerOptions(JsonSerializerDefaults.Web)); }
            catch (JsonException) { continue; }
            if (payload is null || (succeeded.HasValue && payload.Succeeded != succeeded.Value)) continue;
            var started = payload.StartedAt ?? item.CreatedAt;
            var completed = payload.CompletedAt;
            logs.Add(new
            {
                Id = item.Id,
                payload.DeviceId,
                payload.Succeeded,
                Code = payload.Succeeded ? "None" : "Failed",
                Message = payload.ErrorMessage ?? "Synchronization completed.",
                payload.RecordsAccepted,
                payload.DuplicatesIgnored,
                payload.Quarantined,
                payload.Failed,
                StartedAt = started,
                CompletedAt = completed,
                DurationMs = Math.Max(0, (long)(completed - started).TotalMilliseconds)
            });
        }
        var total = logs.Count;
        var items = logs.Skip((page - 1) * pageSize).Take(pageSize).ToList();
        return Pascal(new { items, total, page, pageSize });
    }

    [HttpPost("devices/{id:guid}/sync"), Authorize(Policy = "AdminOnly")]
    public async Task<IActionResult> SyncNow(Guid id, CancellationToken cancellationToken)
    {
        var result = await _devices.SyncNowAsync(id, cancellationToken);
        return result.IsSuccess ? Pascal(result.Value) : Fail(result.Error, result.ErrorCode);
    }

    [HttpPost("devices/{id:guid}/reconnect"), Authorize(Policy = "AdminOnly")]
    public async Task<IActionResult> Reconnect(Guid id, CancellationToken cancellationToken)
    {
        var result = await _devices.TestConnectionAsync(id, cancellationToken);
        return result.IsSuccess ? Pascal(result.Value) : Fail(result.Error, result.ErrorCode);
    }

    [HttpPost("devices/{id:guid}/pause"), Authorize(Policy = "AdminOnly")]
    public async Task<IActionResult> Pause(Guid id, CancellationToken cancellationToken)
    {
        var device = await _db.Devices.SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (device is null) return NotFound();

        device.IsEnabled = false;
        device.Status = "disabled";
        await _db.SaveChangesAsync(cancellationToken);
        return Pascal(new { device.Id, device.IsEnabled, device.Status });
    }

    [HttpPost("devices/{id:guid}/resume"), Authorize(Policy = "AdminOnly")]
    public async Task<IActionResult> Resume(Guid id, CancellationToken cancellationToken)
    {
        var device = await _db.Devices.SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (device is null) return NotFound();

        device.IsEnabled = true;
        device.Status = "offline";
        await _db.SaveChangesAsync(cancellationToken);
        return Pascal(new { device.Id, device.IsEnabled, device.Status });
    }

    [HttpGet("supported-protocols")]
    public IActionResult GetSupportedProtocols()
    {
        var protocols = new[]
        {
            new { Id = "tcp", Name = "TCP (ZKTeco)", Description = "ZKTeco TCP/IP read-only attendance pull; port 4370", Capabilities = new[] { "attendance", "device-info", "connection-test" } },
            new { Id = "isapi", Name = "ISAPI (Hikvision)", Description = "Hikvision ISAPI over HTTP/HTTPS with Digest/Basic authentication", Capabilities = new[] { "attendance", "access-control", "door-control", "employee-sync", "device-info", "connection-test" } }
        };
        return Pascal(protocols);
    }

    private IActionResult Pascal(object value) => new JsonResult(value, new JsonSerializerOptions(JsonSerializerDefaults.Web) { PropertyNamingPolicy = null });

    private IActionResult Fail(string? error, string? code)
    {
        var status = code switch
        {
            "NOT_FOUND" => StatusCodes.Status404NotFound,
            "DUPLICATE_DEVICE" => StatusCodes.Status409Conflict,
            "IN_USE" => StatusCodes.Status409Conflict,
            "UNSUPPORTED_BRAND" or "UNSUPPORTED_CAPABILITY" => StatusCodes.Status422UnprocessableEntity,
            "LICENSE_RESTRICTED" => StatusCodes.Status402PaymentRequired,
            "INVALID_CREDENTIALS" => StatusCodes.Status409Conflict,
            _ => StatusCodes.Status400BadRequest
        };
        return StatusCode(status, new ProblemDetails { Status = status, Title = code ?? "Device operation failed", Detail = error });
    }
}
