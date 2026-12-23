# H08.1 Windows acceptance checklist

Run on clean Windows 10 1809+ and Windows 11 x64 machines, and on the disposable Windows Server GitHub runner.
The macOS build host cannot execute these checks. Record OS build, installer SHA-256, service states, Event Log
entries and `C:\ProgramData\AttendanceSystem\logs\install-*.log`. **Do not mark PASS without executed evidence.**

## A. Build and payload

- [ ] `windows-installer` workflow `regression` job passes (frontend TS/build, backend build, unit and integration).
- [ ] Windows x64 self-contained API/Worker/Setup publish succeeds.
- [ ] Installer SHA-256 and manifest tests pass under Windows PowerShell 5.1 and PowerShell 7.
- [ ] Non-destructive service lifecycle tests pass under Windows PowerShell 5.1 and PowerShell 7.
- [ ] Installer service executable identity and PostgreSQL command-line validation tests pass under Windows PowerShell 5.1 and PowerShell 7.
- [ ] Installer configuration-recovery validator tests pass under Windows PowerShell 5.1 and PowerShell 7.
- [ ] `libSkiaSharp.dll` exists in the Windows publish output.
- [ ] PostgreSQL payload is official **16.16** and contains `initdb.exe`, `pg_ctl.exe`, `pg_dump.exe`, `pg_restore.exe`.
- [ ] Owner BCrypt verifier is supplied only through the protected build secret/path; no plaintext, private key or `.lic` file is shipped.
- [ ] Inno Setup produces `AttendanceSystem-Setup-x64.exe`; version is `1.2.0.0`.
- [ ] `build-manifest.json` and `SHA256SUMS.txt` are generated and match the artifact.
- [ ] Installer is signed if a signing certificate is available; otherwise record unsigned/SmartScreen warning.

## B. Fresh install (offline)

- [ ] Run installer on a network-isolated Windows machine as Administrator.
- [ ] Welcome/prerequisites/disk/reboot checks behave; installer stops on insufficient space or invalid architecture.
- [ ] PostgreSQL is installed/initialized only under `C:\ProgramData\AttendanceSystem\PostgreSQL\data`; no Docker, Node.js, .NET SDK or separately installed PostgreSQL is required.
- [ ] Database port conflict selects a free port; API port conflict selects a free port.
- [ ] Dedicated `attendance_app` role and `attendance` database are created with generated credentials.
- [ ] Database is reachable only on `127.0.0.1:<port>` (no public PostgreSQL exposure).
- [ ] 10 migrations apply (or current count recorded) and default master data is present.
- [ ] `AttendanceSystemPostgres`, `AttendanceSystemApi`, `AttendanceSystemWorker` services are running, automatic, and have restart policy.
- [ ] API and Worker use the same database, image roots, license configuration and generated secrets.
- [ ] `/health` returns 200; `/` and `/onboarding` load.
- [ ] Employee photo/snapshot/backup directories are under ProgramData with restricted ACLs and write access for the service account.
- [ ] Desktop and Start Menu shortcuts exist; URL points to the actual chosen API port.
- [ ] API binds `127.0.0.1` by default and no LAN firewall rule exists.
- [ ] Activate with isolated acceptance owner credential; admin signup works only after activation.
- [ ] Dashboard login, employee create, photo upload/retrieval, and backup work.

## C. Explicit LAN authorization

- [ ] Re-run installer or choose the "Allow LAN browsers" task.
- [ ] Scoped `Attendance System API (<port>)` firewall rule exists for Domain/Private only.
- [ ] API listens on all interfaces only because that task was selected.
- [ ] A second LAN machine can reach the application.
- [ ] PostgreSQL remains loopback-only and is not reachable from the LAN.
- [ ] Uninstall removes only Attendance System’s own firewall rule; it does not modify unrelated firewall/DNS/DHCP/gateway/adapter settings.

## D. Repair/upgrade and data preservation

- [ ] Existing installation is detected; all three services stop safely before replacement in dependency order.
- [ ] Existing service registrations are reused and reconfigured; no service is deleted and recreated, and no duplicate service is created.
- [ ] Effective API/Worker `appsettings.Production.json` files are not replaced by packaged defaults during repair.
- [ ] A pre-upgrade DB backup is created under `ProgramData\AttendanceSystem\backups\pre-upgrade`, verified with `pg_restore --list`, and its manifest SHA-256 matches.
- [ ] Database rows, employee photos, attendance snapshots, device configuration, license/activation, notifications, sync history and backups survive repair/upgrade.
- [ ] A repeated repair preserves the same database records, employee photos, licensing state, service registrations, protected credentials and installer-managed configuration.
- [ ] API/Worker health returns and user can log in after restart.
- [ ] Reboot the machine; all three services restart automatically and data remains available.
- [ ] Cross-version upgrade from an actual previously shipped installer is tested with the previous artifact; record whether it passes. Do not claim automatic migration rollback unless implemented and verified.

## E. Backup, restore and recovery

- [ ] Scheduled/manual backup writes a dump plus `.assets.zip` sidecar into ProgramData backups.
- [ ] Backup integrity manifest/hash matches.
- [ ] Restore into an isolated database/images root is verified; no customer DB is overwritten by the test.
- [ ] Failure of pre-upgrade backup blocks migration with a clear error, preserves all three service registrations, and leaves API/Worker stopped rather than deleted.
- [ ] A failed repair preserves effective configuration, secrets, activation material, customer markers and the original verified backup.
- [ ] Missing-master-configuration recovery uses a validated protected configuration source and preserves license/activation, database credentials and installer-managed configuration.
- [ ] Recovery procedure in `h081-upgrade-uninstall-guide.md` is executable using the bundled PostgreSQL tools.

## F. Uninstall

- [ ] Uninstall removes the three Attendance System services and installed binaries/shortcuts.
- [ ] Uninstall removes installer-owned API firewall rules and does not remove unrelated firewall rules.
- [ ] Uninstall preserves `ProgramData\AttendanceSystem` by default, including DB, photos, snapshots, backups, secrets, logs and activation state.
- [ ] Unrelated PostgreSQL installations/services and databases are untouched.
- [ ] Permanent deletion is a separate explicit action with confirmation.

## G. Evidence retention

- [ ] Save `windows-acceptance.json`, setup logs, service state, `prepare-*.log`, `service-baseline.log`, `install-*.log`, `last-install-error.txt`, firewall output, backup manifest and hashes.
- [ ] Keep failed-run diagnostics; never overwrite a failure with a success claim.
- [ ] Report service registration preservation separately from automatic application availability after failure.
