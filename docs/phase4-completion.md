# Phase 4 completion — closure, security, offline deployment, installer

## Delivered

- **Diagnostics**: real `GET /api/v1/diagnostics` (version, database/migration state, worker heartbeat + staleness,
  outbox pending/dead-letter, last backup metadata, disk space, licence, time zone, device counts/last sync).
  Worker persists a heartbeat every 30 s; backup execution metadata is stored with the dump result.
- **Manual backup** endpoint with confirmation + reason, licence gate and audit; scheduled worker uses the same
  verified service.
- **Restore utility**: `AttendanceSystem.Setup restore --file <dump> --confirm [--safety <path>]`, refuses without
  confirmation, writes a safety dump first, never runs automatically.
- **Security**: token-version invalidation, login throttling, security headers/CSP/HSTS, optional HTTPS redirect,
  confirmed legacy device-door commands, access-level time-zone support, renewal-request download.
- **Frontend**: licence renewal file download, alarm severity, access-level time-zone selector, corrected report notice.
- **Installer source**: `installer/AttendanceSystem.iss` (Inno Setup 6, per-machine service install, ACLs, firewall task,
  shortcuts, launch) and `installer/build-installer.ps1` (self-contained win-x64 publication + SHA256).
- **Release tooling**: `scripts/build-release.sh`, `scripts/run-macos.command`, vendor license guide.
- **Documentation**: installation, offline deployment, backup/restore, security review, quick start, release notes.

## Verified vs not verified

| Item | Status |
|---|---|
| Backend build (0 warnings/errors), unit + PostgreSQL tests | Executed |
| Frontend typecheck + production build | Executed |
| Migration chain on a fresh PostgreSQL 16 database | Executed (6 migrations) |
| Release tree generation (`scripts/build-release.sh`) | Executed on macOS: `release/customer` docs 28 KB, `release/development` publish 34 MB, `release/vendor-private/LicenseTool` 576 KB, SHA256SUMS.txt |
| Runtime smoke | Executed: `/health` 200; anonymous diagnostics 401; 6th failed login 429; security headers present (CSP, nosniff, DENY, no-referrer); authenticated diagnostics requires a real user token (token-version validation rejects unknown subjects by design) |
| Windows installer executable | **Not built** — Inno Setup requires Windows; source + script provided |
| Windows service/IIS runtime behaviour | Not executed (no Windows host) |
| Browser/E2E tests | Not executed (no browser automation available) |
| Physical devices | Not available |

## Release decision

Not production-ready until the installer is compiled and exercised on a Windows host, migrations are applied to a
restored copy of a customer database, a restore drill is performed, and hardware is verified.
