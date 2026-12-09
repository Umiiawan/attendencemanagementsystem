# Project Context — Attendance System

Single-instance, offline/LAN attendance and door-access platform. Read this before changing code; it is the
short version of the architecture and the non-obvious decisions from Phase 1.

## Stack and layout

- .NET 8 (ASP.NET Core API, Worker, Realtime, DAL, Application, Infrastructure), EF Core 8 + PostgreSQL 16.
- React 18 + TypeScript + Vite frontend in `frontend/`.
- Solution `AttendanceSystem.sln`; SDK pinned by `global.json` (8.0.x, `rollForward: latestFeature`).
- Layering: `Application` (contracts/DTOs, no EF), `Infrastructure` (EF, services, licensing, time),
  `DAL` (device drivers), `Realtime` (SignalR hubs), `Api`, `Worker`, `tools`, `tests`.
- Build: `dotnet build AttendanceSystem.sln`. Tests: unit (in-memory EF) and `tests/.../Postgres` (real DB,
  requires `ATTENDANCE_TEST_DB`).

## Non-negotiable invariants

1. **Time**: every event timestamp is stored in UTC. Shift start/end are local wall-clock times interpreted in
   the single installation time zone (`app_settings.TimeZone`, default `Asia/Karachi`). Conversions go through
   `Infrastructure/Time/InstallationTimeZone.cs` (`TimeZoneResolver`). Never use `DateTime.SpecifyKind(..., Utc)`
   on local wall-clock values and never hardcode an offset.
2. **Raw punches are immutable evidence**: `attendance_logs` rows are only inserted, never updated or deleted.
   Summaries and punch pairs are derived and replaced on recompute.
3. **Ingestion is idempotent**: every device event has a deterministic `event_key`
   (`PunchIdentity.Compute`) and a unique index `(device_id, event_key) WHERE event_key IS NOT NULL`.
   Concurrent syncs of one device are serialized with a PostgreSQL advisory transaction lock.
4. **Unmatched badges are quarantined**, not dropped: `unmatched_device_events`, replayed by
   `POST /api/v1/attendance/quarantine/reprocess` once the employee exists.
5. **Status vocabulary** is `present | late | absent | incomplete | half_day | holiday` (`AttendanceStatus`).
   `leave` is deliberately absent: no approved-leave source exists. Absence is only produced for a scheduled
   working day; non-working days without punches produce no summary at all.
6. **Punch policy resolution**: employee → department → configured default (`app_settings.DefaultPunchPolicyId`)
   → `punch_policies.IsDefault` → built-in infinite fallback.
7. **Settings** live in `app_settings` (key/value, validated by `SystemSettingsService`). No secrets are stored
   there: connection strings, JWT key, license private key and device credentials never enter this table.
8. **Users**: BCrypt hashes only, never returned by any endpoint. The last active administrator cannot be
   demoted or deactivated. Bootstrap remains the only way to create the first administrator.

## Where things live

| Concern | File |
|---|---|
| Attendance computation | `src/AttendanceSystem.Infrastructure/Services/PunchProcessor.cs` |
| Time zone conversion | `src/AttendanceSystem.Infrastructure/Time/InstallationTimeZone.cs` |
| Settings | `src/AttendanceSystem.Infrastructure/Services/SystemSettingsService.cs` |
| Departments / Shifts / Users | `Services/DepartmentService.cs`, `ShiftService.cs`, `UserService.cs` |
| Ingestion + quarantine | `PunchProcessor.StoreAndProcessAsync`, `ReprocessQuarantinedAsync` |
| Finalization | `src/AttendanceSystem.Worker/Workers/DailyFinalizerWorker.cs` |
| Device sync + cursor | `src/AttendanceSystem.Worker/Workers/DeviceSyncWorker.cs` |
| Schema | `src/AttendanceSystem.Infrastructure/Persistence/AppDbContext.cs` + `Persistence/Migrations` |
| Setup commands | `tools/AttendanceSystem.Setup/Program.cs` |

## Local commands

```sh
export DOTNET_ROOT=<sdk>; export PATH=$DOTNET_ROOT:$PATH
dotnet build AttendanceSystem.sln
dotnet test tests/AttendanceSystem.UnitTests/AttendanceSystem.UnitTests.csproj
ATTENDANCE_TEST_DB="Host=localhost;Port=5432;Database=attendance_phase1_test;Username=<user>" \
  dotnet test tests/AttendanceSystem.IntegrationTests/AttendanceSystem.IntegrationTests.csproj \
  --filter "FullyQualifiedName~Phase1PersistenceTests"
```

## Phase 2 additions (hardware and access control)

- Device config: host (IP or hostname, 253 chars), port, protocol, time zone, timeout, sync interval, enabled flag,
  model/serial, capabilities, last connected/attempt/sync, consecutive failures, next attempt, last error/code, cursor.
- Credentials: AES-256-GCM at rest (`devices.credentials_encrypted`), key at `Security:DeviceCredentialKeyPath`
  (default `<contentRoot>/secrets/device-credentials.key`, 0600). Never returned, logged or audited. Legacy
  `config_json` credentials are read-only fallback. `DeviceCredentialResolver` is the only path drivers get credentials.
- Drivers: capability flags + `DeviceErrorCode`; unimplemented operations never succeed. ZKTeco = MissingSdk/
  UnsupportedPlatform. Hikvision = ISAPI (info, paginated events, punch/access normalization, employee/card sync,
  door status/control). `HikvisionDriver` accepts an `HttpMessageHandler` for tests.
- Sync: `DeviceSyncService` is the single pass (worker + `POST /devices/{id}/sync`), cursor persists in
  `devices.sync_cursor`, backoff in `DeviceSyncService.NextDelay`, per-device isolation.
- Access evaluation: `IAccessDecisionService` (override → level → time zone schedule → holiday → 24/7). This is
  configuration truth, never proof of hardware enforcement.
- Door events: `DoorEventIngestionService` (vendor id or deterministic key, unique partial index, outbox
  `DoorEventReceived`/`AlarmRaised`). Alarms are acknowledged/resolved with audit.
- Licence policy: `ILicenseEnforcement` (`Active|Grace|ExpiredReadOnly|ClockRollback|NoLicense`) — passive ingestion,
  calculation, backup, reporting and renewal always allowed; management writes and door control blocked when restricted.
- Device operations: confirm + reason + role + capability + licence + 5 s anti-repeat; every attempt audited.


## Phase 3 frontend conventions

- `React 18 + TypeScript strict + Vite + Tailwind + TanStack Query + Zustand + Axios`.
- UI primitives in `src/components/ui` (`DataTable`, `ConfirmDialog`, `Drawer`, `Tabs`, `StatusBadge`, `PageHeader`, `Kpi`, forms, states). Reuse them; do not add component libraries.
- Routes are defined in `src/App.tsx`; every protected route is wrapped in `RequireRole` in addition to sidebar filtering.
- All network calls go through `src/lib/api.ts` (same-origin `/api/v1`, bearer token, 401 redirect, 402 restricted-mode event).
- Realtime uses `useHub` (three hubs) with reconnect handling; never fabricate live events.
- Sensitive operations (door lock/unlock, device sync, employee sync) must send `confirm:true` plus a user-entered reason and display the real per-device result.
- Pages must show honest unavailable states when the backend has no endpoint for a value.


## Phase 4 operational rules

- Diagnostics (`/api/v1/diagnostics`) is admin-only and reports worker state only while the persisted heartbeat is
  younger than two minutes; missing or stale heartbeat is shown as `stale`/`never started`.
- Backups are always verified with `pg_restore --list` before success is reported. Restore requires `--confirm`,
  writes a safety dump first, and is never automatic.
- Sessions carry a `tv` (token version) claim validated against the user row on every request; password resets,
  deactivation and role changes invalidate existing tokens. Tokens issued before this feature upgrade must be
  re-issued by signing in again.
- Login failures are throttled per username+IP (5 per 15 minutes, in-memory).
- Installer source lives in `installer/`; the customer executable is built only on Windows. Release packaging is
  `scripts/build-release.sh`; macOS development launcher is `scripts/run-macos.command`.
- Customer artifacts and the vendor license tool are separated (`release/customer`, `release/vendor-private`).
  The vendor private key never enters the customer package.


## Phase 5 additions

- Device destinations are validated by `DeviceNetworkPolicy` (loopback/RFC1918/link-local/ULA + hostname allowlist;
  public addresses only with `Devices:AllowPublicAddresses=true`). Applied on device create/update.
- Monthly attendance: `GET /attendance/monthly` and `GET /attendance/employee/{id}/calendar`.
- First-run wizard state: `GET /api/v1/setup/state`, `POST /api/v1/setup/progress` (admin only).
- The API serves the SPA from `wwwroot` with a fallback that excludes `/api`, `/health` and `/ws`; development falls
  back to `frontend/dist`.
- `pg_restore` is invoked with libpq arguments, never an Npgsql connection string.
