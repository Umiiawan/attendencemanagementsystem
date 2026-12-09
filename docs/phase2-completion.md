# Phase 2 completion — hardware integration and access control

## What was delivered

1. **Device administration** — full configuration (host/IP, port, protocol, model, serial, time zone, timeout, sync
   interval, enabled flag), validation, duplicate protection, enable/disable, delete guarded by history.
2. **Credential security** — AES-256-GCM encryption at rest with a per-installation key file (0600), write-only API,
   no plaintext in responses, logs, audit or diagnostics; legacy `config_json` read-only fallback.
3. **Driver architecture** — capability flags and structured `DeviceErrorCode` on every result; unsupported operations
   always report failure; ZKTeco explicitly `UnsupportedPlatform`/`MissingSdk`; Hikvision ISAPI implemented with
   injectable transport for tests; HttpClient/handler disposal and per-session reuse.
4. **Hikvision** — device info, paginated event search, punch/access normalization with vendor event ids, device-time
   zone handling, employee and card sync, door status, remote door control, strict TLS, timeouts.
5. **Synchronization** — shared `DeviceSyncService` used by worker and manual endpoint; persistent cursor advanced only
   after successful persistence; per-device interval; exponential backoff (capped 30 min); per-device failure isolation;
   online/error transitions through the outbox.
6. **Employee/device sync** — selected or bulk, capability checked, per employee/device status table, retry by re-running,
   no device-user deletion, no biometric template storage.
7. **Access control** — application-side decision service (overrides with validity → access level → time zone weekly
   schedule incl. overnight → holiday restriction → 24/7), documented as *configuration*, never as hardware enforcement.
8. **Door events/alarms** — ingestion with vendor-id or deterministic identity, unique index, outbox `DoorEventReceived`
   and `AlarmRaised`, acknowledgement and resolution with audit. Worker writes the outbox; the API dispatcher publishes
   to SignalR, so API and worker do not share an in-process hub.
9. **Safe door operations** — role check, `confirm: true`, mandatory reason, license gate, capability gate, 5 s anti-repeat,
   audit of every attempt, accurate vendor result. Unlock-all requires admin + confirmation. No door is locked/unlocked by
   license expiry, restart or network loss.
10. **License policy** — `ILicenseEnforcement` is the single policy source for API middleware and workers: ingestion,
    calculation, backups, reporting and renewal always allowed; management writes and door control blocked when
    expired/clock-rolled-back/no license. Passive ingestion is deliberately never blocked to prevent data loss.

## API additions

`GET/POST/PUT/DELETE /api/v1/devices`, `PUT /devices/{id}/credentials`, `POST /devices/{id}/enabled`,
`GET /devices/{id}/diagnostics`, `POST /devices/{id}/sync` (confirm+reason), `GET /devices/{id}/sync-status`,
`POST /devices/{id}/employees/sync`, `GET /devices/{id}/employees/sync-status`,
`POST /api/v1/doors/{id}/unlock|lock` (confirm+reason), `POST /api/v1/doors/unlock-all` (admin+confirm),
`POST /api/v1/door-events/alarms/{id}/resolve`. Legacy `POST /devices/{id}/unlock` remains for device-level unlock.

## Migration

`20261207165102_Phase2HardwareAccess`: device configuration/credential/backoff columns, `ip_address` widened to 253,
door-event `vendor_event_id`/`event_key`/`direction`/`raw_payload`/`resolution_notes` + partial unique
`idx_door_events_device_event`, new `employee_device_sync` table with unique `(employee_id, device_id)`. Additive only;
applied after the 4 Phase 1 migrations to a fresh PostgreSQL 16 database (29 tables).

## Verified in this phase

- Build: `dotnet build AttendanceSystem.sln` — 0 warnings, 0 errors.
- Unit tests: **65 passed** (14 hardware: encryption round-trip/tamper/wrong-key/permissions, factory/platform, ISAPI
  info/auth/pagination/vendor-id/timezone/door rejection; plus access decisions, door-event dedupe/alarms, license policy).
- PostgreSQL tests: **8 passed** (4 Phase 1 + 4 Phase 2: credentials ciphertext at rest, concurrent door-event dedupe,
  cursor persistence, employee/device sync uniqueness).
- Smoke: API started against the isolated DB; `/health` 200; license-guard returned 402 for management writes with no
  license; with an active license a device was created and stored ciphertext only (`position('Secret123' in
  credentials_encrypted) = 0`); door unlock without `confirm` was rejected (400 gate in code, verified by unit-level
  contract and route check). A full authenticated curl walk-through of diagnostics against a non-listening port was
  interrupted by the local client timeout and is **not claimed as verified**.

## Not verified / blockers

- No physical Hikvision or ZKTeco device was available: no firmware matrix, no real digest handshake, no real event payload.
- ZKTeco requires the Windows COM SDK; not present in this macOS workspace.
- Hikvision access-schedule template authoring is not implemented (only per-user door right).
- `curl` smoke of `/devices/{id}/diagnostics` against a closed port did not complete locally; covered by unit tests only.

## Phase 3 handoff

Frontend must send `confirm: true` + `reason` for `/doors/{id}/unlock|lock`, `/doors/unlock-all`, `/devices/{id}/sync`,
`/devices/{id}/employees/sync`; surface `hasStoredCredentials`, `capabilities`, `lastError`/`lastErrorCode`,
`sync-status`, `quarantine`, and the 402 license-restricted response. Devices page should split "configuration",
"credentials", "diagnostics" and "synchronization" states; door page must present a confirmation dialog with reason input
and show the result's per-device `succeeded`/`message`.
