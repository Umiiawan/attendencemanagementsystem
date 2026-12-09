# Production Readiness Report

**Assessment date:** 2026-12-05  
**Release decision:** **NOT READY FOR PRODUCTION**

The production-readiness work adds explicit database migrations, a guarded setup CLI for initial administrator creation, transactional outbox dispatch for existing attendance/device/license/door-status producers, paginated JSON report previews, installation/deployment guidance, and verified-backup checks. The application builds and the focused unit and PostgreSQL integration suites pass. Production release is blocked by remaining dependency advisories and unverified real deployment/device/restore paths.

## Build status

| Component | Result |
| --- | --- |
| ASP.NET Core API (.NET 8) | Pass, 0 warnings / 0 errors |
| Windows Worker (.NET 8) | Pass, 0 warnings / 0 errors |
| Setup CLI | Pass, 0 warnings / 0 errors |
| Vendor licensing CLI | Pass, 0 warnings / 0 errors |
| Frontend TypeScript/Vite production build | Pass (Vite 5.4.21) |
| Docker Compose configuration | Pass (`docker compose --env-file .env.example config --quiet`) |

## Test status

- Unit tests: **12 passed** (PunchProcessor scenarios).
- PostgreSQL Testcontainers integration tests: **16 passed** (migration application/restart history, administrator bootstrap, license validation/read-only/clock rollback, outbox persistence/dispatch, report previews, and device CRUD).
- A clean database migration was exercised against PostgreSQL 16 in Testcontainers. No production database was accessed.
- No clean restore drill, Windows Server/IIS deployment, browser SignalR end-to-end test, physical access-device test, or load/performance test was performed.

## Completed work

- Generated initial schema and subsequent outbox/installation-state and license-clock migrations. API and Worker do not apply migrations at startup; the Setup CLI explicitly reports/applies them and refuses automatic adoption of a nonempty legacy database without EF history.
- Added one-time, transaction-serialized administrator bootstrap with protected secret comparison, interactive password entry, password hashing, and repeat/concurrency protection.
- Added a database outbox and API dispatcher so persisted punch, attendance-summary, door-status, device status/error, and license-status events can be relayed to SignalR with event IDs and retry/dead-letter state.
- Added server-paginated report preview endpoints and frontend data-table preview/pagination for all eight report types.
- Added a clock rollback read-only safeguard, and tests for its expired-license/read-only behavior.
- Added a repeatable Windows deployment script and database migration/setup documentation.
- Backup worker now checks for a nonempty dump and uses `pg_restore --list` before logging success and doing retention cleanup. The host has PostgreSQL 16 `pg_dump` and `pg_restore`; a scheduled worker backup and clean restore were not executed.
- ZKTeco remains stubbed. Hikvision connection checks use HTTP.

## Dependency security

`npm ci` succeeded. Compatible security updates were applied to Axios (1.22.0), React Router (6.30.6), Vite (5.4.21), and PostCSS (8.5.34). `npm audit` still reports **4 advisories** (2 high, 2 moderate), in required React Router 6 and Vite 5/esbuild lines. `npm audit --omit=dev` still reports **2 React Router advisories** (one high, one moderate). npm offers fixes only by upgrading to React Router 7 and Vite 8; this would break the requested major-version stack. A product/security owner must approve a stack update or accept and mitigate this risk before production deployment.

## Known issues and security concerns

- The current integration suite does not exercise the full API surface, export file generation, live SignalR client receipt, or error/reconnect behavior. Outbox producers do not exist for door-event/alarm ingestion because the repository has no device event-ingestion workflow; those hub messages cannot be claimed as integrated.
- Clock rollback detection is a best-effort timestamp in the same database. Restoring an older database backup or tampering with the host clock and database can defeat it; it is not a tamper-proof licensing control.
- The front-end production build succeeds, but required Router 6 has unresolved production advisories. Vite/esbuild advisories affect developer/build tooling and still prevent a clean full audit.
- Backup archive validation has not yet been verified by an actual Worker schedule run and isolated restore. Local backup retention is not off-host protection or encryption.
- The installer script is not executable-validated here because PowerShell/Windows Server is unavailable. IIS/TLS, WebSocket proxying, firewall configuration, service identity/ACLs, and recovery behavior require deployment-host verification.
- Initial administrator identity has only the existing model's name and username fields; no email field is available. The installer does not invent one.
- Git metadata is absent in this workspace (`git rev-parse` reports that this is not a repository), so no commit could be created.

## Deployment readiness

**Not ready for production.** The build and focused tests are healthy, but the live dependency audit has unresolved high-severity production dependency findings and critical environment-specific deployment/restore/device checks remain outstanding. The Windows deployment script and runbooks are preparation artifacts, not evidence of a validated customer installation.

## Manual tasks before release

1. Choose how to resolve the remaining React Router 6 advisories: approve a React Router 7 migration or a documented, time-limited risk exception with compensating controls.
2. Decide whether to upgrade the frontend build toolchain beyond required Vite 5 to a supported patched major, then rerun build/audit and browser review.
3. Review the EF migration against an isolated copy of the target legacy schema. The Setup CLI intentionally refuses automatic baseline on existing databases.
4. Execute the deployment script on a clean Windows Server staging host; configure IIS/TLS, the Windows Service identity/secrets, service recovery, CORS, firewall rules, and WebSockets.
5. Run an actual Worker backup, verify the archive, restore it into an isolated PostgreSQL database, and document measured RPO/RTO.
6. Test real supported Hikvision devices and customer-supplied ZKTeco SDK behavior after integration, plus SignalR clients through the intended reverse proxy.
7. Configure off-host backup retention/encryption and production monitoring/alerting.
