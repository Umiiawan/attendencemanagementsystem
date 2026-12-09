# Sprint A — backend root-cause repair

## Proven root causes

1. **Employee and device endpoints hung** — `Infrastructure/DependencyInjection.cs` contained a self-referential
   registration: `services.AddScoped<IDeviceDriverFactory>(sp => sp.GetRequiredService<IDeviceDriverFactory>())`.
   Resolving the service re-entered the same factory indefinitely, so every service that depends on the driver
   factory (`EmployeeService`, `DeviceService`, `DeviceSyncService`, `EmployeeDeviceSyncService`) never finished
   construction. Endpoints without that dependency (`/departments`, `/settings`, `/license`, `/punch-policies`)
   were unaffected. Unauthenticated `/employees` returned 401 because authorization rejected before activation.
   The registration was removed; `AddDal()` already registers the singleton.

2. **`/employees*` and `/attendance/daily` returned 500** — EF Core/Npgsql could not translate two patterns:
   - optional-navigation joins (`EF.Property<Guid?>` LEFT JOIN) used by `EmployeeService.Project()`;
   - ordering/filtering performed **after** projecting into custom records (`OrderBy(a => new EmployeeRow(...))`,
     record property filters), which produced the `(object)` join forms.
   Fixed by selecting scalar/anonymous rows, applying filters and ordering on entity columns, and resolving
   department/shift/access-level/punch-policy names with batched lookups (the `EventQueryService` pattern).
   Monthly attendance now aggregates in memory after a scalar join.

3. **Device creation returned 403** — `DeviceCredentialProtector` called `File.SetUnixFileMode` on the *parent
   directory* of the key even when it pre-existed; with a key path in `/tmp` that threw `UnauthorizedAccessException`
   (403). Directory permissions are now restricted only when the directory is created by the protector.

## Verification (isolated PostgreSQL `attendance_e2e`)

| Request | Before | After |
|---|---|---|
| GET /employees | hang >20 s | 200 — 27 ms |
| POST /employees | hang >20 s | 201 — 159 ms |
| GET /employees/{id} | hang | 200 — 9 ms |
| PUT /employees/{id} | hang | 200 — 18 ms |
| GET /employees?search= | 500/hang | 200 — 23 ms |
| GET /devices | hang >20 s | 200 — 24 ms |
| POST /devices | 403/hang | 201 — 69 ms |
| GET/PUT /devices/{id} | hang | 200 — 14/17 ms |
| GET /attendance/daily | 500 | 200 — 27 ms |
| GET /attendance/monthly | 500 | 200 — 15 ms |

Persistence: `SPRINT-2 | Sprint Worker Updated` present in PostgreSQL after create+update; device row stores
ciphertext only (`credentials_encrypted is not null`), no secret in responses. No HTTP 500 remained in the API log.

## Fresh tests

- `dotnet build AttendanceSystem.sln` — 0 warnings, 0 errors.
- Unit tests — 83/83 passed.
- PostgreSQL integration (`Phase1PersistenceTests` + `Phase2PersistenceTests`) — 8/8 passed against
  `attendance_sprint_a_test` (6 migrations).

## Browser (Playwright Core + Chrome)

- login: PASS
- employee creation through the UI: **PASS** (previously blocked)
- employee edit / deactivate / device create / daily attendance in the same scripted run: not completed — the
  script's `Edit` click timed out (element resolved but not actionable) and the run aborted; the duplicate
  `BRW-1` from the first attempt also produced a 409 in the second run. These need a focused re-run.

## Not done in this sprint

- New PostgreSQL regression tests for employees/devices/daily (task item 5) were not added; existing suites passed.
- Windows publications are **stale** (backend source changed) and were not republished.
