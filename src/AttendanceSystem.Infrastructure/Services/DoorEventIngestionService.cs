using System.Security.Cryptography;
using System.Text;
using AttendanceSystem.Application.DTOs.Events;
using AttendanceSystem.DAL;
using AttendanceSystem.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace AttendanceSystem.Infrastructure.Services;

public sealed record DoorEventIngestionResult(int Stored, int Duplicates, int Alarms);

/// <summary>
/// Persists normalized device access events. Identity is the vendor event id when the device provides one,
/// otherwise a deterministic hash of device, badge, time, result and door. Insertion is conflict-safe, so a
/// repeated pull or a concurrent worker cannot create duplicates.
/// </summary>
public sealed class DoorEventIngestionService(AppDbContext db, ILogger<DoorEventIngestionService> logger)
{
    private static readonly string[] AlarmResults = ["forced", "held_open", "emergency_unlock"];

    public async Task<DoorEventIngestionResult> StoreAsync(Guid deviceId, IReadOnlyList<DeviceAccessEvent> events, CancellationToken cancellationToken)
    {
        if (events.Count == 0) return new(0, 0, 0);
        var codes = events.Select(x => x.EmployeeCode.Trim().ToUpperInvariant()).Where(x => x.Length > 0).Distinct().ToArray();
        var employees = codes.Length == 0
            ? new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase)
            : await db.Employees.AsNoTracking()
                .Where(x => codes.Contains(x.EmpCode.ToUpper()))
                .Select(x => new { x.Id, x.EmpCode })
                .ToDictionaryAsync(x => x.EmpCode, x => x.Id, StringComparer.OrdinalIgnoreCase, cancellationToken);

        var doorLinks = await db.Set<AppDoorDevice>().AsNoTracking()
            .Where(x => x.DeviceId == deviceId)
            .OrderBy(x => x.Door!.Name).ThenBy(x => x.DoorId)
            .Select(x => new DoorLink(x.DoorId, x.Door!.Name))
            .ToListAsync(cancellationToken);

        var stored = 0;
        var duplicates = 0;
        var alarms = 0;
        foreach (var item in events)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var door = item.SkipDoorMapping ? null : ResolveDoor(doorLinks, item.DoorIndex);
            var employeeId = employees.TryGetValue(item.EmployeeCode.Trim(), out var id) ? id : (Guid?)null;
            var eventKey = ComputeKey(deviceId, item);
            var storedId = Guid.NewGuid();
            var inserted = await InsertAsync(storedId, deviceId, employeeId, door?.DoorId, item, eventKey, cancellationToken);
            if (!inserted) { duplicates++; continue; }
            stored++;

            db.OutboxEvents.Add(OutboxEventFactory.Create("DoorEventReceived", eventId => new DoorEventDto(
                storedId, employeeId, null, door?.DoorId, door?.Name, deviceId, null, item.EventTime,
                item.Result, item.Reason, null, null) { EventId = eventId }));

            if (AlarmResults.Contains(item.Result))
            {
                alarms++;
                db.OutboxEvents.Add(OutboxEventFactory.Create("AlarmRaised", eventId => new AlarmDto(
                    storedId, door?.DoorId, door?.Name, deviceId, null, item.EventTime, item.Result, item.Reason, null, null)
                { EventId = eventId }));
            }
        }

        await db.SaveChangesAsync(cancellationToken);
        logger.LogInformation("Device {DeviceId} access events: {Stored} stored, {Duplicates} duplicates, {Alarms} alarms",
            deviceId, stored, duplicates, alarms);
        return new(stored, duplicates, alarms);
    }

    public static string ComputeKey(Guid deviceId, DeviceAccessEvent item)
    {
        var payload = !string.IsNullOrWhiteSpace(item.VendorEventId)
            ? $"{deviceId:N}|v|{item.VendorEventId.Trim()}"
            : $"{deviceId:N}|{item.EmployeeCode.Trim().ToUpperInvariant()}|{item.EventTime.ToUniversalTime():O}|{item.Result.Trim().ToLowerInvariant()}|{item.DoorIndex?.ToString() ?? "-"}";
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(payload))).ToLowerInvariant();
    }

    private async Task<bool> InsertAsync(Guid id, Guid deviceId, Guid? employeeId, Guid? doorId, DeviceAccessEvent item,
        string eventKey, CancellationToken cancellationToken)
    {
        var time = item.EventTime.ToUniversalTime();
        if (db.Database.IsRelational())
        {
            var inserted = await db.Database.SqlQuery<Guid>($"""
                INSERT INTO door_events (id, employee_id, door_id, device_id, event_time, result, reason, direction,
                    vendor_event_id, event_key, raw_payload)
                VALUES ({id}, {employeeId}, {doorId}, {deviceId}, {time}, {item.Result}, {item.Reason}, {null},
                    {item.VendorEventId}, {eventKey}, CAST({item.RawPayload} AS jsonb))
                ON CONFLICT (device_id, event_key) WHERE event_key IS NOT NULL DO NOTHING
                RETURNING id
                """).ToListAsync(cancellationToken);
            return inserted.Count > 0;
        }

        if (db.DoorEvents.Local.Any(x => x.DeviceId == deviceId && x.EventKey == eventKey)) return false;
        db.DoorEvents.Add(new AppDoorEvent
        {
            Id = id, EmployeeId = employeeId, DoorId = doorId, DeviceId = deviceId, EventTime = time,
            Result = item.Result, Reason = item.Reason, VendorEventId = item.VendorEventId, EventKey = eventKey,
            RawPayload = item.RawPayload
        });
        return true;
    }

    private static DoorLink? ResolveDoor(IReadOnlyList<DoorLink> links, int? doorIndex)
    {
        if (links.Count == 0) return null;
        if (doorIndex is int index && index >= 0 && index < links.Count) return links[index];
        return links[0];
    }

    private sealed record DoorLink(Guid DoorId, string Name);
}
