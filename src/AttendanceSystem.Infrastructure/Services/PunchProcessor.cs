using System.Security.Cryptography;
using System.Text;
using AttendanceSystem.Application.DTOs.Attendance;
using AttendanceSystem.Application.Services;
using AttendanceSystem.Application.Settings;
using AttendanceSystem.Application.Time;
using AttendanceSystem.Infrastructure.Persistence;
using AttendanceSystem.Infrastructure.Time;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace AttendanceSystem.Infrastructure.Services;

/// <summary>
/// Attendance computation engine. All local/UTC boundary maths goes through <see cref="TimeZoneResolver"/>
/// so shift wall-clock times are never treated as UTC. Raw punches are immutable evidence: they are only
/// inserted, never rewritten. Derived summaries and punch pairs are recomputed idempotently.
/// </summary>
public sealed class PunchProcessor(
    AppDbContext db,
    IInstallationTimeZone installationTimeZone,
    ISystemSettingsService settings) : IPunchProcessor
{
    private static readonly AppPunchPolicy FallbackPolicy = new()
    {
        Id = Guid.Empty, Name = "Fallback", Type = "infinite", DuplicateWindowSec = 60,
        IncompleteHandling = "mark_incomplete", BreakDeductionMin = 0
    };

    // ---------------------------------------------------------------- ingestion

    public async Task<int> StoreAndProcessAsync(Guid deviceId, IReadOnlyList<PunchRecord> punches, CancellationToken cancellationToken)
    {
        if (punches.Count == 0) return 0;
        var zone = await installationTimeZone.GetAsync(cancellationToken);
        await using var transaction = await BeginTransactionIfRelationalAsync(cancellationToken);

        // Serialize ingestion (and the recompute it triggers) per device so concurrent syncs of the same
        // device cannot race on the attendance_logs unique index or the summary upsert.
        if (db.Database.IsRelational())
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtext({"device:" + deviceId.ToString("N")}))", cancellationToken);

        var codes = punches.Select(x => x.EmployeeCode.Trim().ToUpperInvariant()).Distinct(StringComparer.Ordinal).ToArray();
        var employees = await db.Employees
            .Where(x => x.Status == "active" && codes.Contains(x.EmpCode.ToUpper()))
            .Select(x => new { x.Id, x.EmpCode, x.FullName })
            .ToDictionaryAsync(x => x.EmpCode, StringComparer.OrdinalIgnoreCase, cancellationToken);

        var changed = new HashSet<(Guid EmployeeId, DateOnly Date)>();
        var inserted = 0;

        foreach (var punch in punches.OrderBy(x => x.PunchTime))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var code = punch.EmployeeCode.Trim();
            var eventKey = PunchIdentity.Compute(deviceId, code, punch.PunchTime, punch.Direction, punch.VendorEventId);
            var direction = PunchIdentity.NormalizeDirection(punch.Direction);

            if (!employees.TryGetValue(code, out var employee))
            {
                await InsertQuarantinedAsync(deviceId, eventKey, code, punch, direction, cancellationToken);
                continue;
            }

            var logId = Guid.NewGuid();
            if (!await InsertAttendanceLogAsync(logId, employee.Id, deviceId, punch, eventKey, direction, cancellationToken)) continue;

            inserted++;
            changed.Add((employee.Id, TimeZoneResolver.ToLocalDate(zone, punch.PunchTime)));
            db.OutboxEvents.Add(OutboxEventFactory.Create("AttendancePunchReceived", eventId => new AttendanceLogDto(logId,
                employee.Id, employee.EmpCode, employee.FullName, deviceId, punch.DoorId, punch.PunchTime,
                punch.VerificationType, direction ?? "unknown", false) { EventId = eventId }));
        }

        await db.SaveChangesAsync(cancellationToken);
        foreach (var group in changed.GroupBy(x => x.EmployeeId))
            foreach (var date in group.Select(x => x.Date).Distinct())
                await ProcessRangeAsync(date, date, group.Key, cancellationToken);

        if (transaction is not null) await transaction.CommitAsync(cancellationToken);
        return inserted;
    }

    /// <summary>Replays quarantined device events whose employee code now resolves to an active employee.</summary>
    public async Task<int> ReprocessQuarantinedAsync(CancellationToken cancellationToken)
    {
        var zone = await installationTimeZone.GetAsync(cancellationToken);
        var pending = await db.UnmatchedDeviceEvents.Where(x => x.ResolvedAt == null).OrderBy(x => x.PunchTime).ToListAsync(cancellationToken);
        if (pending.Count == 0) return 0;

        var codes = pending.Select(x => x.EmployeeCode.Trim().ToUpperInvariant()).Distinct().ToArray();
        var employees = await db.Employees
            .Where(x => x.Status == "active" && codes.Contains(x.EmpCode.ToUpper()))
            .Select(x => new { x.Id, x.EmpCode })
            .ToDictionaryAsync(x => x.EmpCode, StringComparer.OrdinalIgnoreCase, cancellationToken);
        if (employees.Count == 0) return 0;

        await using var transaction = await BeginTransactionIfRelationalAsync(cancellationToken);
        var changed = new HashSet<(Guid EmployeeId, DateOnly Date)>();
        var resolved = 0;
        foreach (var row in pending)
        {
            if (!employees.TryGetValue(row.EmployeeCode.Trim(), out var employee)) continue;
            var punch = new PunchRecord(row.EmployeeCode, row.PunchTime, row.VerificationType, row.Direction, row.DoorId, row.RawPayload);
            var inserted = await InsertAttendanceLogAsync(Guid.NewGuid(), employee.Id, row.DeviceId, punch, row.EventKey,
                PunchIdentity.NormalizeDirection(row.Direction), cancellationToken);
            row.ResolvedAt = DateTimeOffset.UtcNow;
            row.ResolvedEmployeeId = employee.Id;
            resolved++;
            if (inserted) changed.Add((employee.Id, TimeZoneResolver.ToLocalDate(zone, row.PunchTime)));
        }

        await db.SaveChangesAsync(cancellationToken);
        foreach (var group in changed.GroupBy(x => x.EmployeeId))
            foreach (var date in group.Select(x => x.Date).Distinct())
                await ProcessRangeAsync(date, date, group.Key, cancellationToken);
        if (transaction is not null) await transaction.CommitAsync(cancellationToken);
        return resolved;
    }

    /// <summary>Maps one unmatched device event to a chosen employee, inserts the punch exactly once and recomputes the day.</summary>
    public async Task<bool> MapQuarantinedEventAsync(Guid eventId, Guid employeeId, CancellationToken cancellationToken)
    {
        var zone = await installationTimeZone.GetAsync(cancellationToken);
        var row = await db.UnmatchedDeviceEvents.SingleOrDefaultAsync(x => x.Id == eventId, cancellationToken);
        if (row is null) return false;
        var employee = await db.Employees.SingleOrDefaultAsync(x => x.Id == employeeId && x.Status == "active", cancellationToken);
        if (employee is null) return false;
        if (row.ResolvedAt is not null)
        {
            if (row.ResolvedEmployeeId != employeeId) return false; // already mapped elsewhere: never rewrite evidence
            return true; // idempotent repeat
        }

        await using var transaction = await BeginTransactionIfRelationalAsync(cancellationToken);
        var punch = new PunchRecord(row.EmployeeCode, row.PunchTime, row.VerificationType, row.Direction, row.DoorId, row.RawPayload);
        await InsertAttendanceLogAsync(Guid.NewGuid(), employee.Id, row.DeviceId, punch, row.EventKey,
            PunchIdentity.NormalizeDirection(row.Direction), cancellationToken);
        row.ResolvedAt = DateTimeOffset.UtcNow;
        row.ResolvedEmployeeId = employee.Id;
        await db.SaveChangesAsync(cancellationToken);
        var date = TimeZoneResolver.ToLocalDate(zone, row.PunchTime);
        await ProcessRangeAsync(date, date, employee.Id, cancellationToken);
        if (transaction is not null) await transaction.CommitAsync(cancellationToken);
        return true;
    }

    private async Task<bool> InsertAttendanceLogAsync(Guid logId, Guid employeeId, Guid deviceId, PunchRecord punch,
        string eventKey, string? direction, CancellationToken cancellationToken)
    {
        var punchTime = punch.PunchTime.ToUniversalTime();
        var verification = string.IsNullOrWhiteSpace(punch.VerificationType) ? "unknown" : punch.VerificationType;
        if (db.Database.IsRelational())
        {
            var inserted = await db.Database.SqlQuery<Guid>($"""
                INSERT INTO attendance_logs (id, employee_id, device_id, door_id, punch_time, verification_type, direction, is_processed, raw_payload, event_key, created_at)
                VALUES ({logId}, {employeeId}, {deviceId}, {punch.DoorId}, {punchTime}, {verification},
                        {direction ?? "unknown"}, false, CAST({punch.RawPayload} AS jsonb), {eventKey}, now())
                ON CONFLICT (device_id, event_key) WHERE event_key IS NOT NULL DO NOTHING
                RETURNING id
                """).ToListAsync(cancellationToken);
            return inserted.Count > 0;
        }

        // Non-relational providers (unit tests) cannot execute ON CONFLICT, so dedupe in memory.
        if (db.AttendanceLogs.Local.Any(x => x.DeviceId == deviceId && x.EventKey == eventKey)
            || await db.AttendanceLogs.AnyAsync(x => x.DeviceId == deviceId && x.EventKey == eventKey, cancellationToken)) return false;
        db.AttendanceLogs.Add(new AppAttendanceLog
        {
            Id = logId, EmployeeId = employeeId, DeviceId = deviceId, DoorId = punch.DoorId, PunchTime = punchTime,
            VerificationType = verification, Direction = direction ?? "unknown", IsProcessed = false,
            RawPayload = punch.RawPayload, EventKey = eventKey, CreatedAt = DateTimeOffset.UtcNow
        });
        return true;
    }

    private async Task<bool> InsertQuarantinedAsync(Guid deviceId, string eventKey, string code, PunchRecord punch,
        string? direction, CancellationToken cancellationToken)
    {
        if (db.Database.IsRelational())
        {
            var inserted = await db.Database.SqlQuery<Guid>($"""
                INSERT INTO unmatched_device_events (id, device_id, event_key, employee_code, punch_time, verification_type, direction, door_id, raw_payload, received_at)
                VALUES ({Guid.NewGuid()}, {deviceId}, {eventKey}, {code}, {punch.PunchTime.ToUniversalTime()},
                        {punch.VerificationType}, {direction ?? "unknown"}, {punch.DoorId}, CAST({punch.RawPayload} AS jsonb), now())
                ON CONFLICT (device_id, event_key) DO NOTHING
                RETURNING id
                """).ToListAsync(cancellationToken);
            return inserted.Count > 0;
        }

        if (db.UnmatchedDeviceEvents.Local.Any(x => x.DeviceId == deviceId && x.EventKey == eventKey)
            || await db.UnmatchedDeviceEvents.AnyAsync(x => x.DeviceId == deviceId && x.EventKey == eventKey, cancellationToken)) return false;
        db.UnmatchedDeviceEvents.Add(new AppUnmatchedDeviceEvent
        {
            Id = Guid.NewGuid(), DeviceId = deviceId, EventKey = eventKey, EmployeeCode = code,
            PunchTime = punch.PunchTime.ToUniversalTime(), VerificationType = punch.VerificationType,
            Direction = direction ?? "unknown", DoorId = punch.DoorId,
            RawPayload = punch.RawPayload, ReceivedAt = DateTimeOffset.UtcNow
        });
        return true;
    }

    // ---------------------------------------------------------------- computation

    public async Task<int> ProcessRangeAsync(DateOnly from, DateOnly to, Guid? employeeId, CancellationToken cancellationToken)
    {
        if (to < from) return 0;
        var zone = await installationTimeZone.GetAsync(cancellationToken);
        await using var transaction = await BeginTransactionIfRelationalAsync(cancellationToken);

        var employees = await LoadEmployeesAsync(employeeId, cancellationToken);
        if (employees.Count == 0)
        {
            if (transaction is not null) await transaction.CommitAsync(cancellationToken);
            return 0;
        }

        var policies = await db.PunchPolicies.AsNoTracking().ToListAsync(cancellationToken);
        var defaultPolicy = ResolveGlobalPolicy(policies, await settings.GetDefaultPunchPolicyIdAsync(cancellationToken));
        var calendars = employees.Select(x => x.Shift?.HolidayCalendarId).Where(x => x.HasValue).Select(x => x!.Value).Distinct().ToArray();
        var holidays = calendars.Length == 0
            ? []
            : (await db.Holidays.AsNoTracking()
                .Where(x => calendars.Contains(x.CalendarId) && x.Date >= from.AddDays(-1) && x.Date <= to.AddDays(1))
                .Select(x => new { x.CalendarId, x.Date })
                .ToListAsync(cancellationToken))
              .Select(x => (x.CalendarId, x.Date)).ToHashSet();

        var employeeIds = employees.Select(x => x.Id).ToArray();
        var summaries = await db.AttendanceSummaries
            .Where(x => employeeIds.Contains(x.EmployeeId) && x.Date >= from && x.Date <= to)
            .ToListAsync(cancellationToken);
        var summaryByKey = summaries.ToDictionary(x => (x.EmployeeId, x.Date));
        var summaryIds = summaries.Select(x => x.Id).ToArray();
        var existingPairs = summaryIds.Length == 0
            ? []
            : await db.AttendancePunchPairs.Where(x => summaryIds.Contains(x.SummaryId)).ToListAsync(cancellationToken);
        var pairsBySummary = existingPairs.GroupBy(x => x.SummaryId).ToDictionary(x => x.Key, x => x.OrderBy(p => p.PairIndex).ToList());

        var processed = 0;
        for (var date = from; date <= to; date = date.AddDays(1))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (fetchStart, _) = TimeZoneResolver.LocalDayWindow(zone, date.AddDays(-1));
            var (_, fetchEnd) = TimeZoneResolver.LocalDayWindow(zone, date.AddDays(1));
            var dayLogs = await db.AttendanceLogs
                .Where(x => x.EmployeeId != null && employeeIds.Contains(x.EmployeeId!.Value)
                    && x.PunchTime >= fetchStart && x.PunchTime < fetchEnd)
                .OrderBy(x => x.PunchTime)
                .ToListAsync(cancellationToken);

            foreach (var employee in employees)
            {
                var policy = ResolvePolicy(employee, policies, defaultPolicy);
                var shift = employee.Shift;
                var isHoliday = shift?.HolidayCalendarId is Guid calendarId && holidays.Contains((calendarId, date));
                var isScheduled = shift is not null && IsWorkingDay(shift, date);
                var window = ResolveWindow(zone, date, shift, isScheduled);
                var logs = dayLogs.Where(x => x.EmployeeId == employee.Id && x.PunchTime >= window.Start && x.PunchTime < window.End).ToList();

                if (!isScheduled && !isHoliday && logs.Count == 0)
                {
                    // Not a scheduled working day and nobody punched: never fabricate an absence.
                    if (summaryByKey.Remove((employee.Id, date), out var stale))
                    {
                        db.AttendancePunchPairs.RemoveRange(pairsBySummary.TryGetValue(stale.Id, out var pairList) ? pairList : []);
                        db.AttendanceSummaries.Remove(stale);
                    }
                    continue;
                }

                var computed = Compute(zone, date, policy, shift, isHoliday, isScheduled, logs, window);
                var summary = summaryByKey.GetValueOrDefault((employee.Id, date));
                if (summary is null)
                {
                    summary = new AppAttendanceSummary { Id = Guid.NewGuid(), EmployeeId = employee.Id, Date = date };
                    db.AttendanceSummaries.Add(summary);
                    summaryByKey[(employee.Id, date)] = summary;
                }

                var currentPairs = pairsBySummary.TryGetValue(summary.Id, out var current) ? current : [];
                if (Apply(summary, computed, currentPairs, policy, out var persistedPairs))
                {
                    if (currentPairs.Count > 0) db.AttendancePunchPairs.RemoveRange(currentPairs);
                    db.AttendancePunchPairs.AddRange(persistedPairs);
                    pairsBySummary[summary.Id] = persistedPairs;
                    db.OutboxEvents.Add(OutboxEventFactory.Create("AttendanceSummaryUpdated",
                        eventId => new { employeeId = employee.Id, date, eventId }));
                }

                foreach (var log in logs) if (!log.IsProcessed) log.IsProcessed = true;
                processed++;
            }
        }

        await db.SaveChangesAsync(cancellationToken);
        if (transaction is not null) await transaction.CommitAsync(cancellationToken);
        return processed;
    }

    private static bool Apply(AppAttendanceSummary summary, Computed computed, List<AppAttendancePunchPair> existing,
        AppPunchPolicy policy, out List<AppAttendancePunchPair> persisted)
    {
        persisted = [];
        var pairsChanged = existing.Count != computed.Pairs.Count;
        if (!pairsChanged)
        {
            for (var i = 0; i < existing.Count; i++)
            {
                var pair = computed.Pairs[i];
                var current = existing[i];
                if (current.PairIndex != i || current.InTime != pair.InTime || current.OutTime != pair.OutTime
                    || current.DurationMinutes != pair.Duration || current.IsBreak != pair.IsBreak)
                {
                    pairsChanged = true;
                    break;
                }
            }
        }

        Guid? policyId = policy.Id == Guid.Empty ? null : policy.Id;
        var summaryChanged =
            summary.PolicyId != policyId ||
            summary.FirstIn != computed.FirstIn || summary.LastOut != computed.LastOut ||
            summary.TotalWorkMinutes != computed.WorkMinutes || summary.TotalBreakMinutes != computed.BreakMinutes ||
            summary.LateMinutes != computed.LateMinutes || summary.EarlyOutMinutes != computed.EarlyOutMinutes ||
            summary.OvertimeMinutes != computed.OvertimeMinutes || summary.Status != computed.Status;

        if (!summaryChanged && !pairsChanged) return false;

        summary.PolicyId = policyId;
        summary.FirstIn = computed.FirstIn;
        summary.LastOut = computed.LastOut;
        summary.TotalWorkMinutes = computed.WorkMinutes;
        summary.TotalBreakMinutes = computed.BreakMinutes;
        summary.LateMinutes = computed.LateMinutes;
        summary.EarlyOutMinutes = computed.EarlyOutMinutes;
        summary.OvertimeMinutes = computed.OvertimeMinutes;
        summary.Status = computed.Status;
        summary.ComputedAt = DateTimeOffset.UtcNow;

        persisted = computed.Pairs.Select((pair, index) => new AppAttendancePunchPair
        {
            Id = Guid.NewGuid(), SummaryId = summary.Id, PairIndex = index,
            InTime = pair.InTime, OutTime = pair.OutTime, DurationMinutes = pair.Duration, IsBreak = pair.IsBreak
        }).ToList();
        return true;
    }

    private static Computed Compute(
        TimeZoneInfo zone,
        DateOnly date,
        AppPunchPolicy policy,
        AppShift? shift,
        bool isHoliday,
        bool isScheduled,
        IReadOnlyList<AppAttendanceLog> logs,
        (DateTimeOffset Start, DateTimeOffset End) window)
    {
        var filtered = FilterDuplicates(logs, Math.Max(0, policy.DuplicateWindowSec));
        if (policy.MaxPunchesPerDay is int max && max > 0 && filtered.Count > max)
        {
            // Keep the earliest punches plus the final one so the last-out punch is never truncated away.
            filtered = filtered.Take(max - 1).Append(filtered[^1]).Take(max).ToList();
        }

        var (shiftStart, shiftEnd) = shift is null
            ? (window.Start, window.End)
            : TimeZoneResolver.ShiftWindow(zone, date, shift.StartTime, shift.EndTime);

        var pairs = BuildPairs(filtered, policy.Type, shift, shiftStart, shiftEnd, policy.IncompleteHandling);
        var incomplete = pairs.Any(x => x.OutTime is null);

        var work = pairs.Where(x => !x.IsBreak).Sum(x => x.Duration ?? 0);
        var breakMinutes = pairs.Where(x => x.IsBreak).Sum(x => x.Duration ?? 0);
        var configuredBreak = Math.Max(policy.BreakDeductionMin, shift?.BreakMinutes ?? 0);
        if (breakMinutes == 0 && configuredBreak > 0)
        {
            work = Math.Max(0, work - configuredBreak);
            breakMinutes = configuredBreak;
        }

        var firstWork = pairs.FirstOrDefault(x => !x.IsBreak);
        var lastWork = pairs.LastOrDefault(x => !x.IsBreak);
        DateTimeOffset? firstIn = pairs.Any(x => !x.IsBreak) ? firstWork.InTime : null;
        DateTimeOffset? lastOut = pairs.Any(x => !x.IsBreak) ? lastWork.OutTime : null;

        var grace = shift?.GraceMinutes ?? 0;
        var lateness = 0;
        var earlyOut = 0;
        if (isScheduled && !isHoliday && shift is not null)
        {
            if (firstIn is not null && firstIn > shiftStart.AddMinutes(grace))
                lateness = (int)Math.Round((firstIn.Value - shiftStart.AddMinutes(grace)).TotalMinutes);
            if (lastOut is not null && lastOut < shiftEnd)
                earlyOut = (int)Math.Round((shiftEnd - lastOut.Value).TotalMinutes);
        }

        var scheduledMinutes = isScheduled ? (int)Math.Round((shiftEnd - shiftStart).TotalMinutes) : 0;
        var overtime = incomplete ? 0
            : isHoliday ? work
            : isScheduled ? Math.Max(0, work - scheduledMinutes)
            : work;

        var status = filtered.Count == 0
            ? (isHoliday ? AttendanceStatus.Holiday : AttendanceStatus.Absent)
            : isHoliday ? AttendanceStatus.Holiday
            : incomplete ? (policy.IncompleteHandling == "treat_absent" ? AttendanceStatus.Absent : AttendanceStatus.Incomplete)
            : shift?.HalfDayThresholdMinutes is > 0 and var threshold && work > 0 && work <= threshold ? AttendanceStatus.HalfDay
            : lateness > 0 ? AttendanceStatus.Late
            : AttendanceStatus.Present;

        return new Computed(
            pairs.Select(x => new ComputedPair(x.InTime, x.OutTime, x.Duration, x.IsBreak)).ToList(),
            firstIn, lastOut, work, breakMinutes, lateness, earlyOut, overtime, status);
    }

    private static List<AppAttendanceLog> FilterDuplicates(IReadOnlyList<AppAttendanceLog> logs, int windowSeconds)
    {
        var filtered = new List<AppAttendanceLog>(logs.Count);
        foreach (var log in logs)
            if (filtered.Count == 0 || (log.PunchTime - filtered[^1].PunchTime).TotalSeconds >= windowSeconds)
                filtered.Add(log);
        return filtered;
    }

    private static List<PendingPair> BuildPairs(
        IReadOnlyList<AppAttendanceLog> logs,
        string policyType,
        AppShift? shift,
        DateTimeOffset shiftStart,
        DateTimeOffset shiftEnd,
        string incompleteHandling)
    {
        var pairs = new List<PendingPair>();
        if (logs.Count == 0) return pairs;

        if (policyType == "two_punch" || (policyType == "four_punch" && logs.Count < 4))
        {
            if (logs.Count == 1 && PunchIdentity.NormalizeDirection(logs[0].Direction) == "out"
                && incompleteHandling == "use_shift_end" && logs[0].PunchTime > shiftStart)
            {
                pairs.Add(new PendingPair(shiftStart, logs[0].PunchTime, Minutes(shiftStart, logs[0].PunchTime), false));
                return pairs;
            }

            var firstIn = logs.FirstOrDefault(x => PunchIdentity.NormalizeDirection(x.Direction) != "out") ?? logs[0];
            var lastOut = logs.LastOrDefault(x => PunchIdentity.NormalizeDirection(x.Direction) != "in") ?? logs[^1];
            pairs.Add(lastOut.PunchTime > firstIn.PunchTime
                ? new PendingPair(firstIn.PunchTime, lastOut.PunchTime, Minutes(firstIn.PunchTime, lastOut.PunchTime), false)
                : new PendingPair(firstIn.PunchTime, null, null, false));
            return ApplyMissingOut(pairs, shift, shiftEnd, incompleteHandling);
        }

        if (policyType == "four_punch")
        {
            pairs.Add(new PendingPair(logs[0].PunchTime, logs[1].PunchTime, Minutes(logs[0].PunchTime, logs[1].PunchTime), false));
            pairs.Add(new PendingPair(logs[1].PunchTime, logs[2].PunchTime, Minutes(logs[1].PunchTime, logs[2].PunchTime), true));
            pairs.Add(new PendingPair(logs[2].PunchTime, logs[3].PunchTime, Minutes(logs[2].PunchTime, logs[3].PunchTime), false));
            return pairs;
        }

        var hasDirections = logs.Any(x => PunchIdentity.NormalizeDirection(x.Direction) is not null);
        if (hasDirections)
        {
            PendingPair? open = null;
            foreach (var log in logs)
            {
                var direction = PunchIdentity.NormalizeDirection(log.Direction);
                if (direction == "in")
                {
                    if (open is not null)
                        pairs.Add(open.Value with { OutTime = log.PunchTime, Duration = Minutes(open.Value.InTime, log.PunchTime) });
                    open = new PendingPair(log.PunchTime, null, null, false);
                }
                else if (direction == "out")
                {
                    if (open is not null)
                    {
                        pairs.Add(open.Value with { OutTime = log.PunchTime, Duration = Minutes(open.Value.InTime, log.PunchTime) });
                        open = null;
                    }
                    else if (incompleteHandling == "use_shift_end" && log.PunchTime > shiftStart)
                    {
                        pairs.Add(new PendingPair(shiftStart, log.PunchTime, Minutes(shiftStart, log.PunchTime), false));
                    }
                }
                else if (open is not null)
                {
                    pairs.Add(open.Value with { OutTime = log.PunchTime, Duration = Minutes(open.Value.InTime, log.PunchTime) });
                    open = null;
                }
            }
            if (open is not null) pairs.Add(open.Value);
        }
        else
        {
            for (var i = 0; i < logs.Count; i += 2)
            {
                pairs.Add(i + 1 < logs.Count
                    ? new PendingPair(logs[i].PunchTime, logs[i + 1].PunchTime, Minutes(logs[i].PunchTime, logs[i + 1].PunchTime), false)
                    : new PendingPair(logs[i].PunchTime, null, null, false));
            }
        }

        return ApplyMissingOut(pairs, shift, shiftEnd, incompleteHandling);
    }

    private static List<PendingPair> ApplyMissingOut(List<PendingPair> pairs, AppShift? shift, DateTimeOffset shiftEnd, string incompleteHandling)
    {
        if (incompleteHandling != "use_shift_end" || shift is null) return pairs;
        for (var i = 0; i < pairs.Count; i++)
            if (pairs[i].OutTime is null && shiftEnd > pairs[i].InTime)
                pairs[i] = pairs[i] with { OutTime = shiftEnd, Duration = Minutes(pairs[i].InTime, shiftEnd) };
        return pairs;
    }

    private static int Minutes(DateTimeOffset from, DateTimeOffset to) => Math.Max(0, (int)Math.Round((to - from).TotalMinutes));

    private static (DateTimeOffset Start, DateTimeOffset End) ResolveWindow(TimeZoneInfo zone, DateOnly date, AppShift? shift, bool isScheduled)
    {
        if (shift is null || !isScheduled) return TimeZoneResolver.LocalDayWindow(zone, date);
        var (start, end) = TimeZoneResolver.ShiftWindow(zone, date, shift.StartTime, shift.EndTime);
        return (start.AddMinutes(-30), end.AddHours(3));
    }

    public static bool IsWorkingDay(AppShift shift, DateOnly date)
    {
        if (string.IsNullOrWhiteSpace(shift.WorkingDays)) return true;
        return shift.WorkingDays.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(x => int.TryParse(x, out var day) ? day : -1)
            .Contains((int)date.DayOfWeek);
    }

    private static AppPunchPolicy ResolveGlobalPolicy(IReadOnlyList<AppPunchPolicy> policies, Guid? configuredDefaultId)
    {
        if (configuredDefaultId is Guid configured && policies.FirstOrDefault(x => x.Id == configured) is { } configuredPolicy)
            return configuredPolicy;
        return policies.FirstOrDefault(x => x.IsDefault) ?? policies.FirstOrDefault() ?? FallbackPolicy;
    }

    private static AppPunchPolicy ResolvePolicy(EmployeeRow employee, IReadOnlyList<AppPunchPolicy> policies, AppPunchPolicy globalDefault)
    {
        if (employee.PunchPolicyId is Guid ownId && policies.FirstOrDefault(x => x.Id == ownId) is { } ownPolicy) return ownPolicy;
        if (employee.Department?.DefaultPunchPolicyId is Guid departmentPolicyId
            && policies.FirstOrDefault(x => x.Id == departmentPolicyId) is { } departmentPolicy) return departmentPolicy;
        return globalDefault;
    }

    private async Task<List<EmployeeRow>> LoadEmployeesAsync(Guid? employeeId, CancellationToken cancellationToken)
        => await db.Employees.AsNoTracking()
            .Where(x => x.Status == "active" && (!employeeId.HasValue || x.Id == employeeId.Value))
            .Include(x => x.Shift)
            .Include(x => x.Department)
            .Select(x => new EmployeeRow(x.Id, x.EmpCode, x.Shift, x.Department, x.PunchPolicyId))
            .ToListAsync(cancellationToken);

    private async Task<IDbContextTransaction?> BeginTransactionIfRelationalAsync(CancellationToken cancellationToken)
        => db.Database.IsRelational() && db.Database.CurrentTransaction is null
            ? await db.Database.BeginTransactionAsync(cancellationToken)
            : null;

    public sealed record EmployeeRow(Guid Id, string EmpCode, AppShift? Shift, AppDepartment? Department, Guid? PunchPolicyId);

    private readonly record struct PendingPair(DateTimeOffset InTime, DateTimeOffset? OutTime, int? Duration, bool IsBreak);
    private sealed record ComputedPair(DateTimeOffset InTime, DateTimeOffset? OutTime, int? Duration, bool IsBreak);
    private sealed record Computed(IReadOnlyList<ComputedPair> Pairs, DateTimeOffset? FirstIn, DateTimeOffset? LastOut,
        int WorkMinutes, int BreakMinutes, int LateMinutes, int EarlyOutMinutes, int OvertimeMinutes, string Status);
}

/// <summary>Deterministic device-event identity used for ingestion deduplication.</summary>
public static class PunchIdentity
{
    public static string Compute(Guid deviceId, string employeeCode, DateTimeOffset punchTime, string? direction, string? vendorEventId)
    {
        var payload = vendorEventId is { Length: > 0 }
            ? $"{deviceId:N}|vendor|{vendorEventId.Trim()}"
            : $"{deviceId:N}|{employeeCode.Trim().ToUpperInvariant()}|{punchTime.ToUniversalTime():O}|{NormalizeDirection(direction) ?? "unknown"}";
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(payload))).ToLowerInvariant();
    }

    public static string? NormalizeDirection(string? direction)
    {
        if (string.IsNullOrWhiteSpace(direction)) return null;
        return direction.Trim().ToLowerInvariant() switch
        {
            "in" or "entry" or "checkin" or "check_in" => "in",
            "out" or "exit" or "checkout" or "check_out" => "out",
            _ => null
        };
    }
}
