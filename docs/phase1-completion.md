# Phase 1 completion — core backend and attendance engine repair

Date: 2026-12-07. Scope: audit-driven backend completion. No Phase 2 hardware work started.

## Architecture decisions

1. **One installation time zone.** `app_settings.TimeZone` (default `Asia/Karachi`) is the only source of local
   time. `TimeZoneResolver` converts wall-clock shift times to UTC with DST handling:
   invalid (spring-forward) times move forward minute-by-minute to the next valid instant; ambiguous
   (fall-back) times choose the earliest UTC instant so no one is marked late by the transition.
2. **Attendance date = local date of the punch** in the installation zone. Overnight shifts use the start
   date and extend into the next local day.
3. **Engine repair, not rewrite.** `PunchProcessor` keeps its public contract (`ProcessRangeAsync`,
   `StoreAndProcessAsync`) and adds `ReprocessQuarantinedAsync`. Existing pairing behaviour is preserved where
   tests pinned it (four-punch with fewer than four punches falls back to first-in/last-out).
4. **Immutable evidence.** `attendance_logs` are insert-only. Unmatched reads go to `unmatched_device_events`.
   Summaries/pairs are derived and replaced; obsolete non-working-day summaries are removed because they are
   derived, not evidence.
5. **Idempotent ingestion.** Deterministic `event_key` (SHA-256 over device, code, UTC time, direction, or the
   vendor event id when present) + partial unique index + `ON CONFLICT DO NOTHING` + a per-device advisory
   transaction lock. Concurrent syncs of one device serialize; different devices stay parallel.
6. **Existing duplicates are preserved.** The new unique index is partial (`event_key IS NOT NULL`) and legacy
   rows keep `event_key = NULL`. Nothing is deleted or rewritten; see "Reconciliation" below.
7. **Settings are validated, non-secret key/value rows.** Cron expressions are structurally validated, time
   zones must resolve, numeric ranges are clamped. Connection strings, JWT keys, license keys and device
   credentials are never accepted here.
8. **Policies resolve employee → department → configured default → `IsDefault` → infinite fallback.**

## Implemented functionality

- Time zone correctness across engine, worker finalization, ingestion date bucketing and settings.
- Engine: two/four/infinite policies, direction-aware pairing, duplicate filter, punch truncation preserving
  last-out, missing-in/missing-out repair (`use_shift_end`), `treat_absent`, grace, late status, early
  departure, overtime, break deduction (policy + shift), half-day threshold, holidays, working days,
  overnight shifts, absence only on scheduled days.
- Punch policy selection per employee and per department.
- Ingestion dedupe, quarantine, replay, persisted device cursor.
- Daily finalizer with catch-up and overnight-safe eligibility.
- Master data APIs: departments, shifts, users; system settings; quarantine endpoints.
- Employee create/update accepts `punchPolicyId`; create applies the configured default shift only when the
  caller omitted one.
- Idempotent setup command `configure-defaults`.
- Attendance status filter validation on the API; frontend filter aligned.

## Changed files (grouped)

**Application**: `Settings/SystemSettings.cs`, `Time/IInstallationTimeZone.cs`,
`DTOs/MasterData/MasterDataDtos.cs`, `DTOs/Attendance/AttendanceStatus.cs`, `DTOs/Attendance/AttendanceDtos.cs`,
`DTOs/Attendance/PunchRecord.cs`, `DTOs/Employees/{EmployeeDto,CreateEmployeeRequest,UpdateEmployeeRequest}.cs`,
`Services/{IPunchProcessor,IAttendanceService,IMasterDataServices}.cs`.

**Infrastructure**: `Time/InstallationTimeZone.cs`, `Services/{SystemSettingsService,DepartmentService,
ShiftService,UserService,PunchProcessor,AttendanceService,EmployeeService}.cs`,
`Persistence/{AppDbContext,AppDepartment,AppShift,AppEmployee,AppAttendanceEntities,AppSetting,AppDevice}.cs`,
`Persistence/Migrations/20261207164153_Phase1CoreBackend*.cs`, `DependencyInjection.cs`.

**API**: `Controllers/{DepartmentsController,ShiftsController,UsersController,SettingsController,AttendanceController}.cs`.

**Worker**: `Workers/DailyFinalizerWorker.cs`, `Workers/DeviceSyncWorker.cs`, `Workers/BackupWorker.cs`,
`Workers/LicenseMonitorWorker.cs`.

**Tools**: `tools/AttendanceSystem.Setup/Program.cs` (`configure-defaults`).

**Frontend**: `features/attendance/AttendancePage.tsx` (status filter only).

**Tests**: `UnitTests/PunchProcessing/PunchProcessorTests.cs`, `IntegrationTests/Postgres/Phase1PersistenceTests.cs`.

**Build**: `AttendanceSystem.sln`, `global.json`, `.config/dotnet-tools.json`.

## New API endpoints

| Method | Route | Policy |
|---|---|---|
| GET | `/api/v1/departments?page&pageSize&search&active` | AnyRole |
| GET | `/api/v1/departments/{id}` | AnyRole |
| POST | `/api/v1/departments` | AdminOnly |
| PUT | `/api/v1/departments/{id}` | AdminOnly |
| POST | `/api/v1/departments/{id}/activate` \| `/deactivate` | AdminOnly |
| DELETE | `/api/v1/departments/{id}` | AdminOnly |
| GET | `/api/v1/shifts?active` , `/api/v1/shifts/{id}` | AnyRole |
| POST/PUT/DELETE | `/api/v1/shifts`, `/api/v1/shifts/{id}` | AdminOnly |
| GET | `/api/v1/users?page&pageSize&search` , `/{id}` | AdminOnly |
| POST | `/api/v1/users` | AdminOnly |
| PUT | `/api/v1/users/{id}` | AdminOnly |
| POST | `/api/v1/users/{id}/reset-password` | AdminOnly |
| GET | `/api/v1/settings` | AnyRole |
| PUT | `/api/v1/settings` | AdminOnly |
| GET | `/api/v1/attendance/quarantine?page&pageSize` | AdminOrHr |
| POST | `/api/v1/attendance/quarantine/reprocess` | AdminOnly |

Contract additions (backward compatible): `EmployeeDto.punchPolicyId/punchPolicyName`; create/update employee
accepts `punchPolicyId`. `GET /api/v1/attendance/daily` now rejects unknown status values with 400.

## Migration

`20261207164153_Phase1CoreBackend`:

- columns: `shifts.{working_days,holiday_calendar_id,break_minutes,half_day_threshold_minutes,is_active}`,
  `departments.{is_active,default_punch_policy_id}`, `employees.punch_policy_id`,
  `devices.sync_cursor`, `attendance_logs.event_key`;
- tables: `app_settings`, `unmatched_device_events`;
- indexes: `idx_att_logs_device_event` (unique, partial), `idx_att_pairs_summary`, `idx_unmatched_device_event`
  (unique), `idx_unmatched_pending`, unique `shifts.name`, unique `access_levels.name`, unique
  `(devices.ip_address, port)`, FK/name indexes for the new columns.

Compatibility: additive only; no column dropped or rewritten; existing rows keep working. The three unique
indexes over existing data (shift name, access-level name, device address) can fail if duplicates already
exist — see reconciliation below. Verified by applying all four migrations to a fresh PostgreSQL 16 database.

## Reconciliation of pre-existing duplicates

Nothing is deleted or rewritten. Legacy `attendance_logs` keep `event_key = NULL` and are excluded from the
unique index. Before deploying to an existing installation, run these read-only checks and resolve the output
with the customer:

```sql
SELECT name, count(*) FROM shifts GROUP BY name HAVING count(*) > 1;
SELECT name, count(*) FROM access_levels GROUP BY name HAVING count(*) > 1;
SELECT ip_address, port, count(*) FROM devices GROUP BY ip_address, port HAVING count(*) > 1;
-- Legacy duplicate punches (visible evidence, never removed automatically):
SELECT device_id, employee_id, punch_time, direction, count(*)
FROM attendance_logs WHERE event_key IS NULL
GROUP BY 1,2,3,4 HAVING count(*) > 1;
```

If a unique index cannot be created, the migration stops before changing data; rename/deduplicate through the
application or a reviewed manual script after backing up.

## Initial configuration

`AttendanceSystem.Setup.exe configure-defaults` (run after `migrate`, before `admin-bootstrap`):

- inserts `app_settings` defaults (time zone `Asia/Karachi`, finalization `15 0 * * *`, catch-up 3 days,
  license warning 15 days, backup `0 23 * * *`/`backups`/30 days, sync 30 s, lookback 24 h);
- creates the default punch policy `Standard` (two-punch), shift `General` (09:00–17:00, Mon–Fri) and
  department `General` only when none exist;
- stores the default policy/shift ids in settings.

It never creates users, never overwrites existing rows and is safe to re-run. The secure administrator
bootstrap is unchanged.

## Build and test results (executed)

Environment: macOS (arm64), .NET SDK 8.0.428 installed to `/tmp/dotnet-sdk`, PostgreSQL 16.15 local.

- `dotnet restore AttendanceSystem.sln` — OK.
- `dotnet build AttendanceSystem.sln` — succeeded, 0 warnings, 0 errors.
- `dotnet test tests/AttendanceSystem.UnitTests` — **36 passed, 0 failed**.
- `ATTENDANCE_TEST_DB=...attendance_phase1_test dotnet test tests/AttendanceSystem.IntegrationTests --filter
  Phase1PersistenceTests` — **4 passed, 0 failed** (concurrent ingestion, last administrator, master data,
  settings validation).
- `dotnet run --project tools/AttendanceSystem.Setup -- migrate` — applied 4 migrations to
  `attendance_phase1_test` (28 tables); `configure-defaults` created policy/shift/department and settings.
- Frontend `npm run build` — succeeded (Vite 5.4.21, 0 TypeScript errors) after the status-filter change.
- Runtime smoke (API against the isolated database, Production environment): `/health` 200 `Healthy`; unauthenticated `/api/v1/settings` 401; bad login 401; authenticated `/api/v1/{settings,departments,shifts,users,attendance/quarantine,license/status}` all 200.

Not executed: Testcontainers suite (`DevicesApiTests`, needs Docker), hardware tests (forbidden), customer
databases.

## Remaining blockers

1. Device credentials have no write path (`devices.config_json` is never populated by the API), so Hikvision
   authentication and ZKTeco operations remain unusable. Phase 2.
2. No door-event ingestion → alarms/live monitor stay empty. Phase 2.
3. License is not enforced inside the Worker processes. Needs a product decision (stop capture vs read-only).
4. Absence marking depends on employees having shifts; employees without a shift are intentionally skipped
   rather than defaulted (data quality task for the customer).
5. Frontend management screens for the new master data/settings endpoints are Phase 3.

## Frontend contracts required for Phase 3

- `GET/POST/PUT /api/v1/departments`, `/api/v1/shifts`, `/api/v1/users`, `/api/v1/settings` shapes as in
  `Application/DTOs/MasterData/MasterDataDtos.cs` and `Application/Settings/SystemSettings.cs`.
- `GET /api/v1/employees` now returns `punchPolicyId`/`punchPolicyName`; create/update accept `punchPolicyId`.
- `GET /api/v1/attendance/quarantine` + `POST /api/v1/attendance/quarantine/reprocess` for the operations screen.
- Attendance daily `status` accepts only `present|late|absent|incomplete|half_day|holiday`; unknown values
  return 400.
- Settings `PUT` requires the admin role; `GET` is available to all authenticated roles.

## Hardware integration requirements for Phase 2

- A credential write path for `devices.config_json` (username/password) with encryption at rest and no read-back.
- Hikvision: verify `/ISAPI/AccessControl/AcsEvent` paging, event id source (for `VendorEventId`), and pull
  window behaviour against real firmware; then access-event ingestion into `door_events`.
- ZKTeco: vendor SDK/DLL integration (`PullSDK`/`zkemkeeper`) implementing the existing `IDeviceDriver`
  contract, including `PullPunchesAsync` and device-side employee sync.
- Both drivers: surface `VendorEventId` into `PunchRecord` so event identity can be vendor-authoritative.
