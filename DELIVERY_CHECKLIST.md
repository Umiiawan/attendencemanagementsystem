# Delivery checklist

- [x] Backend release build (0 warnings / 0 errors)
- [x] Frontend production build and TypeScript typecheck
- [x] Unit tests (83 passed)
- [x] PostgreSQL/API integration tests (47 passed on a fresh test database)
- [x] Browser regression suites: Sprint C 34/34, Sprint D 8/8, Sprint E 3/3, Sprint F 20/20 (65/65)
- [x] Sprint D RSA-only and owner-subscription expiry scenarios updated with meaningful assertions
- [x] Owner activation, one-time onboarding, login, expiry, grace, renewal and persistence
- [x] Windows x64 self-contained publications (API 112 MB, Worker 108 MB, Setup 107 MB, frontend included)
- [x] Offline PostgreSQL 16.10 x64 payload (41 MB) and VC++ runtime (24 MB), hashes verified
- [x] Complete Inno Setup installer source and install/uninstall PowerShell helpers
- [x] GitHub Actions Windows build workflow and owner credential procedure
- [x] macOS self-contained Setup tool published; `owner-credential path` executed
- [x] Customer package staging with PDFs, LICENSE, notices, release notes, known limitations and SHA-256 sums
- [ ] Compile `AttendanceSystem-Setup-x64.exe` (BLOCKED: no Windows host/Inno Setup here)
- [ ] Windows clean offline install, activation, signup, login, dashboard, employee, reports, renewal
      (BLOCKED: no Windows host)
- [ ] Windows reboot, LAN access, repair, upgrade, uninstall preservation (BLOCKED: no Windows host)
- [ ] Installer code signing (optional; not performed)
- [ ] Physical Hikvision acceptance (unverified; no physical commands attempted)
- [ ] ZKTeco support (read-only TCP pull implemented; physical acceptance and employee sync not implemented)
- [x] Installer 1.1.0 preflight, resumable recovery, protected service configuration, diagnostics and build workflow
- [ ] Actual Windows installer execution and Windows 10/11 acceptance (BLOCKED here; CI acceptance job implemented but not executed)
- [ ] Network-disabled runtime verification on Windows (BLOCKED)
