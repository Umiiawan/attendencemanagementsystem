# H08 Windows delivery preflight checklist (H07.4)

The final installer is **not** built or validated in H07.4. Existing installer documentation remains the build procedure.
Database engine **is PostgreSQL**, not SQLite; the installer bundles PostgreSQL 16.16. H07.4 tests used PostgreSQL
(Testcontainers and local PostgreSQL), and no SQLite claim is made.

## Packaging inputs to verify on Windows x64

- [ ] Self-contained .NET 8 publish of API, Worker and Setup (`win-x64`), including `SkiaSharp` and
      `SkiaSharp.NativeAssets.Win32` runtime native DLLs.
- [ ] Frontend production `dist` copied into the API web root.
- [ ] All EF migrations compiled into `AttendanceSystem.Infrastructure.dll` (current count: 10).
- [ ] Bundled PostgreSQL 16.16 x64 binaries, VC++ 2015-2022 x64 runtime, PostgreSQL service initialization.
- [ ] Config/secrets under protected ProgramData paths; JWT key, license public key, device key, PostgreSQL
      credentials and owner credential hash supplied through protected configuration (never Git).
- [ ] Persistent local paths for `EmployeePhotoStorage:Path` and `AttendanceSnapshotStorage:Path`; ensure the
      Worker and API use the same absolute paths.
- [ ] `pg_dump.exe` and `pg_restore.exe` available beside Setup/Worker; bundled PostgreSQL includes them.
- [ ] Backup directory writable by the Worker and protected by Windows ACLs; image asset `.assets.zip` sidecars
      are written beside dumps and included in retention.
- [ ] API Windows service with `ASPNETCORE_URLS` and the frontend SPA fallback; Worker Windows service using the
      same connection string, license/HWID, image paths, and Worker settings.
- [ ] ASP.NET Core WebSockets enabled for SignalR (`/ws/attendance`, `/ws/devices`, `/ws/doors`).
- [ ] Firewall rules scoped to required HTTP/HTTPS and management access; ZKTeco TCP 4370 and Hikvision ISAPI
      only reachable on the intended local network.
- [ ] PowerShell/ACL checks for ProgramData config, secrets, backups, photo/snapshot roots.
- [ ] First-run wizard/admin bootstrap and owner activation flow verified; no default password embedded.
- [ ] Existing `docs/windows-installer-build.md` build and acceptance gates executed on Windows; not claimed here.
- [ ] H08 physical-device acceptance: ZKTeco TCP (16/40-byte firmware evidence), Hikvision ISAPI, direct Ethernet,
      snapshot compatibility (currently BLOCKED), Windows service restart/recovery, and PostgreSQL restore drill.

## H07.4 software release gates

- Backend build: PASS on macOS arm64 development host.
- Unit tests: 124 passed.
- Integration tests: 64 passed (current baseline before any further test additions).
- Browser regression harness: retained under `frontend/e2e/h074-regression.mjs` with
  `scripts/verify-browser-regression.sh`; verifies actual browser flows against an isolated PostgreSQL DB.
- Backup/restore harness: retained at `scripts/verify-backup-restore.sh`.
- Physical Windows and hardware validation remain H08 gates.
