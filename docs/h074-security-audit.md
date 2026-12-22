# H07.4 security audit

Scope: API/Worker source, browser client, authentication/authorization, device adapters, image decoding and storage,
backup/archive handling, discovery, SignalR and licensing surfaces. This is a practical code review plus executed
tests; it is not a penetration test of a customer network or a formal cryptographic audit.

## Verified fixes

| Finding | Fix | Evidence |
|---|---|---|
| Browser employee-photo upload could send `Content-Type: application/json` because the API client defaults to JSON, causing multipart model binding to report `The file field is required`. | Photo upload now explicitly requests multipart form encoding so the browser supplies the boundary. | `frontend/src/features/employees/hooks/useEmployees.ts`; browser harness employee photo create/replace/remove passes. |
| Device ingestion inserted `raw_payload` as text into a PostgreSQL `jsonb` column, so every physical-style punch with raw payload failed at insert. | Both attendance and unmatched-event inserts cast the parameter to `jsonb`. | `src/AttendanceSystem.Infrastructure/Services/PunchProcessor.cs`; separate-process Worker fixture passes. |
| Hikvision XML parsing did not explicitly disable DTD/entity processing at the reader level. | Added a hardened `XmlReader` with `DtdProcessing.Prohibit`, no resolver and a document size cap. | `src/AttendanceSystem.DAL/Drivers/HikvisionDriver.cs`. |
| Backup image sidecars were extractable without a manifest or size limit, allowing mismatched dump/assets or archive resource exhaustion. | Assets archive now includes a dump file name, byte count and SHA-256 manifest; restore verifies the dump before extraction, rejects unknown folders/unsafe paths, caps entry count, per-entry size and total extraction size. | `BackupService.cs`, `tools/AttendanceSystem.Setup/Program.cs`; `scripts/verify-backup-restore.sh` passes manifest/hash and isolated restore checks. |
| `DeviceControlController` used a non-UTC `DateTime` in a PostgreSQL timestamp query and returned camelCase fields to a PascalCase device-control client; route also had an invalid hook call in its SignalR effect. | Query uses a UTC `DateTimeOffset`; controller serializes device-control DTOs in the shape the existing client expects; hooks are no longer called inside an effect; routes/navigation expose the control center and a real sync-history endpoint from completed sync outbox events. | `DeviceControlController.cs`, `DeviceControlCenter.tsx`, `App.tsx`, `Sidebar.tsx`; browser harness passes Device Control Center/sync history. |
| Discovery protocol list advertised generic HTTP, PUSH/ADMS and CSV/XLSX file import that have no implementation. | Protocols endpoint now lists only the implemented ZKTeco TCP and Hikvision ISAPI adapters. | `DeviceControlController.GetSupportedProtocols`; compatibility matrix. |
| Discovery's 16-probe limit was asserted only from constants/configuration. | Added a behavioral test using a controlled probe override that measures actual simultaneous probe execution and 256-target cap. | `tests/AttendanceSystem.UnitTests/DeviceDiscovery/BoundedNetworkDiscoveryTests.cs`; 124 unit tests pass. |
| Integration test dependency resolved vulnerable `SSH.NET 2023.0.0`. | Added direct `SSH.NET 2026.0.1` reference; full `dotnet list package --vulnerable --include-transitive` now reports no vulnerable packages. | `AttendanceSystem.IntegrationTests.csproj`; vulnerability command. |

## Reviewed controls and residual risks

- **JWT/session:** HS256 key must be at least 32 UTF-8 bytes; issuer, audience, expiry and token version are
  configured/checked. Tokens are sent in the `Authorization` header, not cookies; CSRF is therefore not applicable to
  the API. There is no refresh-token rotation; token expiry and token-version revocation are the session controls.
- **Passwords and login:** user passwords use BCrypt via the configured hasher; login and activation import have
  `LoginAttemptLimiter` / `ActivationRequestLimiter` checks. The anonymous license status endpoint is intentionally
  readable and is not rate-limited; it exposes only non-secret activation/vendor metadata. Owner credential is BCrypt
  hashed and stored mode 600.
- **RBAC/resource authorization:** controllers use role policies for management and admin actions. A new photo-role
  test confirms guards can read a photo but cannot upload/delete, HR can upload/delete, and unauthenticated reads
  fail. Notification read state is scoped by user id. Role checks remain the primary boundary; tests cover the
  photo route but not every role/controller combination.
- **Device endpoints and credentials:** device credentials are AES-GCM encrypted with a local generated key; stored
  credentials fail closed when undecryptable and are not returned in API DTOs. Device network policy allows private,
  loopback and configured hosts only unless public addresses are explicitly enabled. No PUSH/ADMS endpoint exists;
  no authentication claim is made for a nonexistent PUSH surface.
- **Discovery:** maximum 256 unique targets per scan and 16 concurrent probes enforced by code and behavior test;
  public/multicast addresses rejected; link-local limited to the current `/24`; no automatic registration; scans are
  serialized. Manual scans still require an administrator and a known interface id from the server-side interface
  list; users can choose any active interface, but address filtering applies. No uncontrolled network scan was run.
- **Logging/error leakage:** production exception middleware returns a generic 500 detail; correlation IDs are
  included. Device sync notification messages are sanitized; credentials and raw protocol payloads are not logged by
  the new paths. Serilog debug SQL logs can include query text in development/test logs, so production log levels
  must be reviewed at H08.
- **SQL/XSS/XXE/SSRF:** application SQL is parameterized except explicit `SqlQuery` inserts whose values are
  parameters/casts; React escapes rendered values. Hikvision XML is hardened as above. Device HTTP addresses pass host
  policy; TLS validation is not disabled. No custom HTML rendering of user input was found.
- **Uploads/archives/paths:** photos are decoded and re-encoded/validated, size/dimension bounded, written to generated
  storage names under a safe root, and served through authenticated endpoints; backup restore rejects traversal,
  unknown roots, missing/mismatched manifests and oversized archives. Archive size caps are 100,000 entries,
  256 MB per entry and 8 GB total, which is large enough for normal deployments but still an explicit ceiling.
- **Rate limiting/DoS:** login/activation throttles exist; API request concurrency/global rate limits are not
  configured. The API and Worker are LAN/deployment services; H08 should add reverse-proxy/connection limits if
  exposed beyond the trusted LAN. Discovery scan concurrency is bounded.
- **Licensing:** unchanged rules remain enforced by license middleware and activation service (6-month subscription
  default, 7-day grace, owner activation, renewal/read-only reporting); H07.4 did not weaken licensing. Existing
  license/activation tests remain in the full suite.

## Image/privacy audit

- **SkiaSharp version/platform/license:** production image code uses SkiaSharp **2.88.8** with
  `SkiaSharp.NativeAssets.Win32` and `SkiaSharp.NativeAssets.macOS` 2.88.8; `System.Drawing.Common` was removed.
  The package is MIT licensed (NuGet metadata points to the Microsoft license link; package/project is MIT;
  notice added to `THIRD-PARTY-NOTICES.md`). Checked package vulnerability metadata with
  `dotnet list ... --vulnerable --include-transitive`: no SkiaSharp advisory is reported. Newer SkiaSharp 3.x exists;
  no advisory currently justifies a risky codec upgrade before H08, but version currency should be reviewed there.
- **Decode/validation:** `EmployeePhotoStorage` enforces 5 MB and 2048 px limits, validates PNG/JPEG/WebP decode via
  `SKCodec` and full `SKBitmap.Decode`, rejects malformed data, never trusts client file names for storage paths and
  writes generated thumbnail/photo paths under the configured root. Image privacy/snapshot services remove expired
  snapshots while preserving employee photos and attendance, and reject unsafe roots.
- **Authorization/URLs:** photo GET endpoints require an authenticated role; upload/delete are admin/HR; API
  response URLs do not include storage credentials. Integration tests cover unauthorised reads, malformed/oversized
  uploads, decode acceptance and role enforcement.
- **Residual:** no fuzzing of native codec inputs and no security review of the SkiaSharp native binaries themselves
  was performed; photo/snapshot retention and backup restore paths are covered by automated harnesses, but physical
  Windows ACL validation remains H08.

## Not claimed

- No penetration test, no formal vulnerability scan of frontend dependencies beyond the NuGet audit, no physical
  Windows or device test, and no independent review of every controller (the audit focused on the surfaces listed
  above). Missing controls listed under residual risks are H08 follow-ups, not silently accepted production claims.
