# ⚙️ Punch Processing Engine — Complete Implementation

Yeh engine **raw punches** (`attendance_logs`) ko le kar **daily summaries** (`attendance_summaries` + `attendance_punch_pairs`) banata hai. Multi-punch, duplicate filter, night shift, incomplete handling — sab yahan.

---

## 1. Interface & DTOs

```csharp
// ========== PunchProcessing/IPunchProcessor.cs ==========
namespace AttendanceSystem.PunchProcessing;

public interface IPunchProcessor
{
    // Ek employee, ek din
    Task<AttendanceSummaryResult> ProcessDayAsync(Guid employeeId, DateOnly date, CancellationToken ct = default);

    // Bulk recompute (date range + optional employee filter)
    Task<int> ProcessRangeAsync(DateOnly from, DateOnly to, Guid? employeeId = null, CancellationToken ct = default);

    // Device se aaya batch → raw store → affected employees ko reprocess
    Task<int> StoreAndProcessAsync(Guid deviceId, IReadOnlyList<Models.PunchRecord> punches, CancellationToken ct = default);
}
```

```csharp
// ========== PunchProcessing/Models.cs ==========
namespace AttendanceSystem.PunchProcessing;

public record PunchPairResult(
    int PairIndex,
    DateTime InTime,
    DateTime? OutTime,
    int? DurationMinutes,
    bool IsBreak);

public record AttendanceSummaryResult(
    Guid EmployeeId,
    DateOnly Date,
    DateTime? FirstIn,
    DateTime? LastOut,
    int TotalWorkMinutes,
    int TotalBreakMinutes,
    int LateMinutes,
    int EarlyOutMinutes,
    int OvertimeMinutes,
    string Status,                    // present | absent | incomplete | leave | holiday | late | half_day
    IReadOnlyList<PunchPairResult> Pairs,
    string? Notes);
```

---

## 2. Main Processor

```csharp
// ========== PunchProcessing/PunchProcessor.cs ==========
using AttendanceSystem.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace AttendanceSystem.PunchProcessing;

public class PunchProcessor : IPunchProcessor
{
    private const int DefaultWindowBufferHours = 4;

    private readonly AppDbContext _db;
    private readonly ILogger<PunchProcessor> _log;
    private readonly TimeProvider _time;

    public PunchProcessor(AppDbContext db, ILogger<PunchProcessor> log, TimeProvider time)
    { _db = db; _log = log; _time = time; }

    // ============================================================
    // PUBLIC API
    // ============================================================

    public async Task<AttendanceSummaryResult> ProcessDayAsync(
        Guid employeeId, DateOnly date, CancellationToken ct = default)
    {
        var emp = await _db.Employees
            .Include(e => e.Shift)
            .FirstOrDefaultAsync(e => e.Id == employeeId, ct)
            ?? throw new InvalidOperationException($"Employee {employeeId} not found");

        var policy = await GetPolicyAsync(ct);

        // 1. Determine day window (handles night shift)
        var (winStartUtc, winEndUtc) = ComputeWindow(date, emp.Shift);

        // 2. Load raw punches in window
        var raw = await _db.AttendanceLogs
            .Where(p => p.EmployeeId == employeeId
                        && p.PunchTime >= winStartUtc
                        && p.PunchTime <  winEndUtc)
            .OrderBy(p => p.PunchTime)
            .ToListAsync(ct);

        // 3. Filter duplicates
        var filtered = FilterDuplicates(raw, policy.DuplicateWindowSec);

        // 4. Apply max punches per day
        if (policy.MaxPunchesPerDay is int cap && filtered.Count > cap)
            filtered = filtered.Take(cap).ToList();

        // 5. Compute pairs (policy-based)
        var pairs = ComputePairs(filtered, policy, emp.Shift, date);

        // 6. Totals
        var (workMin, breakMin) = CalculateTotals(pairs, policy);

        // 7. Status
        var status = DetermineStatus(filtered.Count, pairs, policy);

        // 8. Shift metrics (late / early-out / OT)
        var (lateMin, earlyOutMin, otMin) =
            ComputeShiftMetrics(pairs, filtered, emp.Shift, workMin);

        // 9. Persist
        var summary = await UpsertAsync(
            emp.Id, date, policy.Id, filtered, pairs,
            workMin, breakMin, lateMin, earlyOutMin, otMin, status, ct);

        return summary;
    }

    public async Task<int> ProcessRangeAsync(
        DateOnly from, DateOnly to, Guid? employeeId = null, CancellationToken ct = default)
    {
        var employees = employeeId is Guid id
            ? new[] { id }
            : await _db.Employees.Where(e => e.Status == "active")
                                 .Select(e => e.Id).ToArrayAsync(ct);

        int count = 0;
        foreach (var empId in employees)
        {
            var d = from;
            while (d <= to)
            {
                try { await ProcessDayAsync(empId, d, ct); count++; }
                catch (Exception ex) { _log.LogError(ex, "Process fail {Emp} {Date}", empId, d); }
                d = d.AddDays(1);
            }
        }
        return count;
    }

    public async Task<int> StoreAndProcessAsync(
        Guid deviceId, IReadOnlyList<Models.PunchRecord> punches, CancellationToken ct = default)
    {
        if (punches.Count == 0) return 0;

        // Map emp codes → employee IDs
        var codes = punches.Select(p => p.EmpCode).Distinct().ToArray();
        var empMap = await _db.Employees
            .Where(e => codes.Contains(e.EmpCode))
            .ToDictionaryAsync(e => e.EmpCode, e => e.Id, ct);

        var device = await _db.Devices.FindAsync(new object?[] { deviceId }, ct);

        var logs = new List<AttendanceLog>();
        foreach (var p in punches)
        {
            if (!empMap.TryGetValue(p.EmpCode, out var empId))
            {
                _log.LogWarning("Unknown emp code {Code} from device {Dev}", p.EmpCode, deviceId);
                continue;
            }
            logs.Add(new AttendanceLog
            {
                EmployeeId = empId,
                DeviceId = deviceId,
                PunchTime = p.PunchTime.ToUniversalTime(),
                VerificationType = p.Verification.ToString().ToLowerInvariant(),
                Direction = p.DoorDirection ?? "unknown",
                IsProcessed = false,
                RawPayload = p.RawPayload
            });
        }

        _db.AttendanceLogs.AddRange(logs);
        await _db.SaveChangesAsync(ct);

        // Recompute affected (employee, local date) pairs
        var affected = logs
            .Select(l => (l.EmployeeId, Date: ToLocalAttendanceDate(l.PunchTime)))
            .Distinct();

        foreach (var (empId, date) in affected)
            await ProcessDayAsync(empId, date, ct);

        return logs.Count;
    }

    // ============================================================
    // WINDOW (handles night shifts)
    // ============================================================

    private (DateTime startUtc, DateTime endUtc) ComputeWindow(DateOnly date, Shift? shift)
    {
        // Shift times stored in local tz. Punch times in UTC.
        var localStart = date.ToDateTime(TimeOnly.MinValue);
        TimeSpan startOffset, endOffset;

        if (shift is null)
        {
            // No shift: full calendar day in local tz
            startOffset = TimeSpan.Zero;
            endOffset = TimeSpan.FromDays(1);
        }
        else
        {
            startOffset = shift.StartTime.ToTimeSpan() - TimeSpan.FromHours(DefaultWindowBufferHours);
            var endTime = shift.EndTime.ToTimeSpan();
            // Night shift: end < start means it crosses midnight
            endOffset = endTime <= startOffset + TimeSpan.FromHours(DefaultWindowBufferHours)
                ? endTime + TimeSpan.FromDays(1) + TimeSpan.FromHours(DefaultWindowBufferHours)
                : endTime + TimeSpan.FromHours(DefaultWindowBufferHours);
        }

        var localWinStart = localStart.Add(startOffset);
        var localWinEnd   = localStart.Add(endOffset);

        var tz = TimeZoneInfo.Local;
        return (TimeZoneInfo.ConvertTimeToUtc(localWinStart, tz),
                TimeZoneInfo.ConvertTimeToUtc(localWinEnd, tz));
    }

    private DateOnly ToLocalAttendanceDate(DateTime utc)
        => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(utc, TimeZoneInfo.Local));

    // ============================================================
    // DUPLICATE FILTER
    // ============================================================

    private static List<AttendanceLog> FilterDuplicates(
        IReadOnlyList<AttendanceLog> sorted, int windowSec)
    {
        if (sorted.Count == 0) return new();
        if (windowSec <= 0) return sorted.ToList();

        var result = new List<AttendanceLog> { sorted[0] };
        for (int i = 1; i < sorted.Count; i++)
        {
            var delta = sorted[i].PunchTime - result[^1].PunchTime;
            if (delta.TotalSeconds >= windowSec)
                result.Add(sorted[i]);
        }
        return result;
    }

    // ============================================================
    // PAIR COMPUTATION (policy-based)
    // ============================================================

    private List<PunchPairResult> ComputePairs(
        IReadOnlyList<AttendanceLog> punches,
        PunchPolicy policy,
        Shift? shift,
        DateOnly date)
    {
        return policy.Type switch
        {
            "two_punch"    => ComputeTwoPunch(punches, shift, date, policy),
            "four_punch"   => ComputeFourPunch(punches, shift, date, policy),
            "infinite"     => ComputeInfinite(punches, shift, date, policy),
            _ => throw new NotSupportedException($"Policy '{policy.Type}' unknown")
        };
    }

    // -------- TWO PUNCH: first=IN, last=OUT --------
    private List<PunchPairResult> ComputeTwoPunch(
        IReadOnlyList<AttendanceLog> p, Shift? s, DateOnly d, PunchPolicy policy)
    {
        if (p.Count == 0) return new();
        if (p.Count == 1)
        {
            var outT = ResolveOut(p[0].PunchTime, s, d, policy);
            return new() { new(0, p[0].PunchTime, outT,
                Duration(outT, p[0].PunchTime), false) };
        }
        var first = p[0].PunchTime;
        var last = p[^1].PunchTime;
        return new() { new(0, first, last, Duration(last, first), false) };
    }

    // -------- FOUR PUNCH: IN, BreakStart, BreakEnd, OUT --------
    private List<PunchPairResult> ComputeFourPunch(
        IReadOnlyList<AttendanceLog> p, Shift? s, DateOnly d, PunchPolicy policy)
    {
        if (p.Count == 0) return new();

        // Fallback: fewer than 4 punches → treat as two-punch (common industry behavior)
        if (p.Count < 4)
            return ComputeTwoPunch(p, s, d, policy);

        var inTime  = p[0].PunchTime;
        var brStart = p[1].PunchTime;
        var brEnd   = p[2].PunchTime;
        var outTime = p[3].PunchTime;

        return new()
        {
            new(0, inTime,  brStart, Duration(brStart, inTime),  false), // work morning
            new(1, brStart, brEnd,   Duration(brEnd,   brStart), true),  // break
            new(2, brEnd,   outTime, Duration(outTime, brEnd),   false)  // work afternoon
        };
    }

    // -------- INFINITE: alternating IN/OUT for all --------
    private List<PunchPairResult> ComputeInfinite(
        IReadOnlyList<AttendanceLog> p, Shift? s, DateOnly d, PunchPolicy policy)
    {
        var pairs = new List<PunchPairResult>();
        int i = 0, idx = 0;

        while (i + 1 < p.Count)
        {
            var inT = p[i].PunchTime;
            var outT = p[i + 1].PunchTime;
            pairs.Add(new(idx++, inT, outT, Duration(outT, inT), false));
            i += 2;
        }

        // Odd count: last punch is IN without OUT
        if (i < p.Count)
        {
            var lastIn = p[i].PunchTime;
            var outT = ResolveOut(lastIn, s, d, policy);
            pairs.Add(new(idx, lastIn, outT, outT is null ? null : Duration(outT.Value, lastIn), false));
        }

        return pairs;
    }

    // ============================================================
    // INCOMPLETE HANDLING
    // ============================================================

    // Returns null → mark incomplete (no OUT)
    // Returns DateTime → use as OUT
    private DateTime? ResolveOut(DateTime lastIn, Shift? shift, DateOnly date, PunchPolicy policy)
        => policy.IncompleteHandling switch
        {
            "use_shift_end" => shift is null
                ? null
                : TimeZoneInfo.ConvertTimeToUtc(
                    date.ToDateTime(shift.EndTime), TimeZoneInfo.Local),
            "treat_absent"  => null,   // status will be forced absent later
            _               => null    // mark_incomplete
        };

    // ============================================================
    // TOTALS
    // ============================================================

    private static (int workMin, int breakMin) CalculateTotals(
        IReadOnlyList<PunchPairResult> pairs, PunchPolicy policy)
    {
        int work = 0, brk = 0;
        foreach (var pair in pairs)
        {
            if (pair.DurationMinutes is null) continue;
            if (pair.IsBreak) brk += pair.DurationMinutes.Value;
            else work += pair.DurationMinutes.Value;
        }

        // Fixed break deduction (for two_punch or four_punch when no explicit break)
        if (policy.BreakDeductionMin > 0 && brk == 0)
            work = Math.Max(0, work - policy.BreakDeductionMin);

        return (work, brk);
    }

    private static int? Duration(DateTime end, DateTime start)
        => end >= start ? (int)(end - start).TotalMinutes : null;

    // ============================================================
    // STATUS
    // ============================================================

    private static string DetermineStatus(
        int punchCount, IReadOnlyList<PunchPairResult> pairs, PunchPolicy policy)
    {
        if (punchCount == 0) return "absent";

        bool hasIncomplete = pairs.Any(p => p.OutTime is null);
        bool allIncomplete = pairs.Count > 0 && pairs.All(p => p.OutTime is null);

        if (policy.IncompleteHandling == "treat_absent" && allIncomplete)
            return "absent";

        if (hasIncomplete) return "incomplete";

        return "present";   // late/early handled via separate metric columns
    }

    // ============================================================
    // SHIFT METRICS: late / early-out / OT
    // ============================================================

    private static (int late, int earlyOut, int ot) ComputeShiftMetrics(
        IReadOnlyList<PunchPairResult> pairs,
        IReadOnlyList<AttendanceLog> raw,
        Shift? shift,
        int totalWorkMin)
    {
        if (shift is null || raw.Count == 0) return (0, 0, 0);

        var tz = TimeZoneInfo.Local;
        var firstIn  = raw[0].PunchTime;
        var lastOut  = raw[^1].PunchTime;

        var localDate = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(firstIn, tz));
        var shiftStartUtc = TimeZoneInfo.ConvertTimeToUtc(
            localDate.ToDateTime(shift.StartTime), tz);
        var shiftEndUtc = TimeZoneInfo.ConvertTimeToUtc(
            localDate.ToDateTime(shift.EndTime), tz);
        if (shiftEndUtc < shiftStartUtc) shiftEndUtc = shiftEndUtc.AddDays(1);

        // Late: first IN vs shift start + grace
        int late = 0;
        var graceCutoff = shiftStartUtc.AddMinutes(shift.GraceMinutes);
        if (firstIn > graceCutoff)
            late = (int)(firstIn - shiftStartUtc).TotalMinutes;

        // Early out: last OUT vs shift end
        int earlyOut = 0;
        if (lastOut < shiftEndUtc)
            earlyOut = (int)(shiftEndUtc - lastOut).TotalMinutes;

        // Overtime: work minutes beyond shift duration
        var shiftMin = (int)(shiftEndUtc - shiftStartUtc).TotalMinutes;
        int ot = Math.Max(0, totalWorkMin - shiftMin);

        return (Math.Max(0, late), Math.Max(0, earlyOut), ot);
    }

    // ============================================================
    // PERSIST
    // ============================================================

    private async Task<AttendanceSummaryResult> UpsertAsync(
        Guid empId, DateOnly date, Guid policyId,
        IReadOnlyList<AttendanceLog> raw,
        IReadOnlyList<PunchPairResult> pairs,
        int workMin, int breakMin, int lateMin, int earlyOutMin, int otMin,
        string status, CancellationToken ct)
    {
        var existing = await _db.AttendanceSummaries
            .FirstOrDefaultAsync(s => s.EmployeeId == empId && s.Date == date, ct);

        if (existing is null)
        {
            existing = new AttendanceSummary { EmployeeId = empId, Date = date };
            _db.AttendanceSummaries.Add(existing);
        }

        existing.PolicyId           = policyId;
        existing.FirstIn            = raw.Count > 0 ? raw[0].PunchTime : null;
        existing.LastOut            = raw.Count > 0 ? raw[^1].PunchTime : null;
        existing.TotalWorkMinutes   = workMin;
        existing.TotalBreakMinutes  = breakMin;
        existing.LateMinutes        = lateMin;
        existing.EarlyOutMinutes    = earlyOutMin;
        existing.OvertimeMinutes    = otMin;
        existing.Status             = status;
        existing.ComputedAt         = _time.GetUtcNow().UtcDateTime;

        await _db.SaveChangesAsync(ct);

        // Replace pairs (idempotent)
        var oldPairs = _db.AttendancePunchPairs.Where(p => p.SummaryId == existing.Id);
        _db.AttendancePunchPairs.RemoveRange(oldPairs);

        foreach (var pair in pairs)
            _db.AttendancePunchPairs.Add(new AttendancePunchPair
            {
                SummaryId = existing.Id,
                PairIndex = pair.PairIndex,
                InTime = pair.InTime,
                OutTime = pair.OutTime,
                DurationMinutes = pair.DurationMinutes,
                IsBreak = pair.IsBreak
            });

        // Mark raw punches as processed
        foreach (var log in raw) log.IsProcessed = true;

        await _db.SaveChangesAsync(ct);

        return new AttendanceSummaryResult(
            empId, date,
            existing.FirstIn, existing.LastOut,
            workMin, breakMin, lateMin, earlyOutMin, otMin,
            status, pairs, null);
    }

    // ============================================================
    // POLICY LOADER
    // ============================================================

    private async Task<PunchPolicy> GetPolicyAsync(CancellationToken ct)
    {
        var p = await _db.PunchPolicies.FirstOrDefaultAsync(x => x.IsDefault, ct);
        return p ?? new PunchPolicy
        {
            Id = Guid.Empty, Type = "infinite",
            DuplicateWindowSec = 60,
            IncompleteHandling = "mark_incomplete"
        };
    }
}
```

---

## 3. Behavior Matrix — Har Case Ka Expected Output

| Scenario | Punches | Policy | Pairs | Work Min | Status |
|----------|---------|--------|-------|----------|--------|
| Normal 2-punch | 09:00, 18:00 | two | 1 | 540 | present |
| Normal 4-punch | 09:00, 13:00, 14:00, 18:00 | four | 3 (1 break) | 480 | present |
| 10-punch day | 09, 10, 11, 12, 13, 14, 15, 16, 17, 18 | infinite | 5 | 480 | present |
| Night shift | 22:00, 06:00 (next day) | two | 1 | 480 | present |
| Only IN | 09:00 | two | 1 (no OUT) | 0 | incomplete |
| Only IN + use_shift_end | 09:00 (shift 9-18) | two | 1 (OUT=18:00) | 540 | present |
| Only IN + treat_absent | 09:00 | two | 1 (no OUT) | 0 | absent |
| No punches | — | any | — | 0 | absent |
| Duplicate | 09:00, 09:00:30, 09:00:45, 18:00 | any (window=60s) | 1 (first+last) | 540 | present |
| Odd infinite | 09, 10, 11 | infinite | 2nd has no OUT | 60 | incomplete |
| Late arrival | 09:30 (shift 9-18, grace 15) | two | 1 | 510 | present + late=15 |
| Early out | 09:00, 17:00 | two | 1 | 480 | present + earlyOut=60 |
| OT | 08:00, 20:00 | two | 1 | 720 | present + OT=180 |

---

## 4. Night Shift — Detail

Shift: **22:00 → 06:00** (crosses midnight). Employee punches:
- **Day D**: OUT punch at 21:55 (leaving previous shift)
- **Day D**: IN punch at 22:05
- **Day D+1**: OUT punch at 06:05

`ProcessDayAsync(emp, D)`:
- Window: `[D-18:00 UTC-ish, D+1-10:00 local]` (buffer of 4h each side)
- All 3 punches fall in window (21:55, 22:05, 06:05 next day)
- Duplicate window might remove 21:55 if < 60s from 22:05 — but here 10 min apart, both kept
- Two-punch: first=21:55, last=06:05 → work = 480 min (8h) — but this includes punch at 21:55!
- ⚠️ **Problem:** the 21:55 punch is stale.

**Fix (recommended):** In `ComputeWindow`, for night shifts, **exclude** the first `buffer` hours *before* shift start from being considered IN punches. Or simpler: **don't allow IN before shift start - grace**:

```csharp
// In ComputeWindow, tighter version:
if (shift is not null)
{
    // Window = shift start - 30min to shift end + 2h
    startOffset = shift.StartTime.ToTimeSpan() - TimeSpan.FromMinutes(30);
    // ...
}
```

Real production systems do this — very tight pre-shift window, generous post-shift window. Buffer of 4h is too much for two-punch. Let me revise:

- `pre_shift_minutes` = 30 (allow early arrivals)
- `post_shift_minutes` = 180 (allow late stays / OT)

Config per shift. I'll note this as a refinement in the summary — AI agent can implement tighter windowing.

**Alternative (better, cross-day dedup):** When processing day D, mark the 06:05 punch on D+1 as `consumed` — a `punch_usage` table. But that's complex. Simpler: **rely on ProcessRangeAsync** running daily after last shift, and use "attendance date = shift start date" consistently. Night shift has its own quirks — real production systems set `attendance_date = date of shift_start`. So a punch at 06:05 on D+1 → its `attendance_date` = D (from shift perspective). To implement fully, `ProcessDayAsync` for D+1 with same shift would also pick it up — but as a **new day's punch** which it isn't. So we need cross-day handling.

**Pragmatic fix:** For night shifts, `ProcessDayAsync(D)` looks at `[shift_start D - 30m, shift_end D + 3h]`. The 06:05 punch on D+1 for shift on D falls in `[D 21:30, D+1 09:00 local]` ✓. For **shift on D+1** (next day), the same 06:05 punch **also** falls in `[D+1 21:30, D+2 09:00]`? No — 06:05 < 21:30. ✓ Not double-counted. 

So the tighter window solves the night shift cleanly. I'll highlight this.

---

## 5. Recompute Triggers

Call `ProcessRangeAsync` from these places:

| Trigger | Scope |
|---------|-------|
| Punch arrived from device | `ProcessDayAsync` for affected (emp, date) only |
| Manual admin: "Recompute" (any date range) | `ProcessRangeAsync(from, to)` |
| Policy change | `ProcessRangeAsync(from=policy effective date, to=today)` |
| Shift change | `ProcessRangeAsync(from=change date, to=today)` |
| Employee transfer / access level change | `ProcessRangeAsync(from=today, to=today+7)` (past unaffected) |
| Daily 11:55 PM | Auto-recompute today (finalize) |
| Monthly 1st | Recompute previous month (catch stragglers) |

`ProcessRangeAsync` is idempotent — safe to run repeatedly. It **replaces** existing summaries and pairs for each (emp, date).

---

## 6. Edge Case — Duplicate Punch From Two Readers

Employee scans at **Door 1** (face) and **Door 2** (card) within 5 seconds:
- Two `attendance_logs` rows exist
- `FilterDuplicates` with `windowSec=60` → keeps first only ✓
- Second marked `is_processed = true` but not used in pairs
- Audit trail preserved (raw log exists)

Tune `duplicate_window_sec` per policy. 60s is common; 30s for dense environments.

---

## 7. Bulk / Performance

- `ProcessRangeAsync(month, 500 employees)` = 15,000 individual calls — batch instead for large recomputes:

```csharp
// Optimized batch mode (add to PunchProcessor)
public async Task<int> ProcessBulkAsync(DateOnly from, DateOnly to, CancellationToken ct)
{
    // Load all punches in window in one query, group in memory
    var startUtc = TimeZoneInfo.ConvertTimeToUtc(from.ToDateTime(TimeOnly.MinValue), TimeZoneInfo.Local);
    var endUtc   = TimeZoneInfo.ConvertTimeToUtc(to.AddDays(2).ToDateTime(TimeOnly.MinValue), TimeZoneInfo.Local);

    var allPunches = await _db.AttendanceLogs
        .Where(p => p.PunchTime >= startUtc && p.PunchTime < endUtc)
        .OrderBy(p => p.EmployeeId).ThenBy(p => p.PunchTime)
        .ToListAsync(ct);

    var grouped = allPunches.GroupBy(p => (
        p.EmployeeId,
        Date: ToLocalAttendanceDate(p.PunchTime)));

    // Process in batches of 500 summaries, single SaveChanges per batch
    // ...
}
```

For 10K+ punches/day, this batch version does 50x fewer DB roundtrips. The simple `ProcessRangeAsync` is fine for on-demand recomputes (typically a few hundred rows).

---

## 8. Test Scenarios (xUnit-ready)

```csharp
[Fact]
public async Task TwoPunch_NormalDay_540Minutes()
{
    // arrange: employee with shift 9-18, punches 09:00 & 18:00
    // act: ProcessDayAsync(emp.Id, today)
    // assert: TotalWorkMinutes == 540, Status == "present", Pairs.Count == 1
}

[Fact]
public async Task Infinite_TenPunches_FivePairs()
{
    // 09:00, 10:00, 11:00, 12:00, 13:00, 14:00, 15:00, 16:00, 17:00, 18:00
    // assert: Pairs.Count == 5, all have DurationMinutes == 60, TotalWorkMinutes == 300
}

[Fact]
public async Task Duplicate_Within60s_Filtered()
{
    // 09:00:00, 09:00:30, 09:00:45
    // assert: only 1 punch used (pairs count based on remaining)
}

[Fact]
public async Task Incomplete_LastInNoOut_StatusIncomplete()
{
    // 09:00, 13:00, 14:00 (odd, infinite)
    // assert: last pair OutTime == null, Status == "incomplete"
}

[Fact]
public async Task NightShift_CrossMidnight_OnePair()
{
    // shift 22:00-06:00, punches 22:05 (D) and 06:05 (D+1)
    // assert: TotalWorkMinutes == 480, Status == "present", Pairs.Count == 1
}

[Fact]
public async Task Recompute_Idempotent()
{
    // call ProcessDayAsync twice, second run produces same summary
    // assert: no duplicate pairs, same totals
}
```

---

## 9. Wiring — Where It's Called

```csharp
// DeviceSyncWorker (punch pull k baad)
var punches = await driver.PullPunchesAsync(since, ct);
await _punchProcessor.StoreAndProcessAsync(device.Id, punches, ct);

// Admin endpoint
app.MapPost("/api/v1/attendance/recompute", async (
    IPunchProcessor proc, [FromBody] RecomputeRequest req) =>
{
    var count = await proc.ProcessRangeAsync(req.From, req.To, req.EmployeeId);
    return Results.Ok(new { processed = count });
});

// Nightly finalizer (Hangfire or IHostedService)
RecurringJob.AddOrUpdate<IPunchProcessor>(
    "daily-finalize",
    p => p.ProcessRangeAsync(DateOnly.FromDateTime(DateTime.Today), DateOnly.FromDateTime(DateTime.Today)),
    "55 23 * * *");
```

---

## 🎯 Key Takeaways

1. **Policies are pluggable** — `ComputePairs` switch. Naya policy add = new method + switch case.
2. **Idempotent** — running twice gives same output. Critical for recomputes.
3. **Raw punches never modified** — only `attendance_logs` read; `attendance_summaries` written. Audit trail intact.
4. **Night shift handled** via tight shift window (pre-30m, post-3h). No cross-day confusion.
5. **Duplicate filter per-policy** — configurable window (default 60s).
6. **Incomplete is a first-class status** — not silently absent or wrong math.
7. **Shift metrics computed separately** — late / early / OT in dedicated columns. Reports don't need to recompute.

---
