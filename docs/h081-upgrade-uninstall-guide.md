# Attendance System — upgrade, recovery and uninstall guide (H08.1)

## Upgrade and repair safety

The installer is designed to detect an existing installation. Before applying migrations, it:

1. Captures a non-secret service baseline, then stops existing `AttendanceSystemApi`, `AttendanceSystemWorker` and
   `AttendanceSystemPostgres` services in dependency order. Service **registrations are retained**; they are not
   deleted and recreated.
2. Reuses the existing PostgreSQL cluster and protected credentials; it never recreates an existing data directory,
   resets the application database password, or accepts a conflicting PostgreSQL service registration.
3. Creates and verifies a **pre-upgrade database backup** under:

   `C:\ProgramData\AttendanceSystem\backups\pre-upgrade\pre-upgrade-<timestamp>-from-<old-version>.dump`

   The backup is made with the bundled `pg_dump.exe` in custom format and verified with `pg_restore.exe --list`.
   A matching `pre-upgrade-manifest.json` records the SHA-256, byte count, database name, previous installer version
   and photo/snapshot file counts. The manifest and dump are revalidated before migrations. If backup creation or
   verification fails, migration stops without changing the database.
4. Preserves the database, employee photos, attendance snapshots, device configuration, license/activation state,
   notification/synchronization data, settings, logs and existing backups.
5. Applies EF Core migrations without resetting the database and restarts services.
6. Does not claim automatic rollback of incompatible database migrations. Recovery uses the pre-upgrade backup and
   the procedure below.

### Service lifecycle and failed repair

The installation helper uses create-or-reconfigure logic for `AttendanceSystemApi` and `AttendanceSystemWorker`. It
creates a registration only when one is genuinely absent, reuses an existing registration, validates that the
registration belongs to this application, and updates paths, startup settings, dependencies, recovery policy and
environment values in place. On a failed repair the existing registrations remain present. Services may be stopped;
the installer does **not** automatically restart application services after an arbitrary failure.

The PostgreSQL service is created only when absent. An existing `AttendanceSystemPostgres` registration is reused
after verifying its executable/data directory and documented account. A conflicting or unrelated registration is
rejected rather than overwritten. The documented NetworkService-to-LocalSystem fallback changes the account in place
without deleting the service.

The installer records a non-secret pre-install service baseline (including original running/stopped states), the
current service states, services created during the current run, whether migrations started/completed and whether
configuration was written. These details are included in `logs\service-baseline.log`, the installation log, the
diagnostic ZIP and `last-install-error.txt`.

Service registration preservation is **not the same as full application availability**. A failed repair can leave
registered services stopped because the helper does not restart them automatically. Review the recorded stage,
migration flags and configuration state, then rerun the installer. Do not manually start services against unverified
configuration or database state.

### Configuration preservation and recovery

`C:\ProgramData\AttendanceSystem\config\appsettings.Production.json` remains the authoritative protected master
configuration. The effective API/Worker `appsettings.Production.json` files are generated from it. Inno Setup installs
packaged defaults as `appsettings.Production.template.json` and does not overwrite the effective files during repair.

If the master configuration is missing, the helper recovers installer-managed settings only from a validated,
protected existing API production configuration, the protected secret files or the protected non-secret installer
state. Installer-managed values include
database connection identity, JWT key reference, license/activation settings, vendor settings, storage paths, API port
and binding. It never silently generates a replacement database password, JWT key or device credential key for an
existing installation; if required material cannot be recovered, installation fails with an actionable diagnostic.
Arbitrary manual overrides outside the installer-managed keys are not guaranteed to be preserved. This is a
documented limitation rather than a claim of transactional installation rollback.

Same-version repair/upgrade is exercised by the Windows acceptance workflow. **Cross-version upgrade from an actual
previously shipped installer remains a release gate** and must be tested with that installer artifact.

**Binary rollback limitation:** Inno Setup replaces the application files before it starts the installer helper, and
the installer does not keep a copy of the previous binaries. If the helper fails before migrations (for example
during pre-upgrade backup verification), the database, secrets, employee photos, snapshots and backups remain intact,
but the old application binaries are no longer available for automatic rollback. Service registrations are preserved,
but services are not automatically restarted. Run the last known-good installer again to restore binaries; the
installer itself cannot roll back binaries.

## Recovery procedure if an upgrade fails

1. Stop `AttendanceSystemApi` and `AttendanceSystemWorker`; stop `AttendanceSystemPostgres` if it is running. Do not
   delete the service registrations; the next installer run reuses them.
2. Preserve the failed logs under `C:\ProgramData\AttendanceSystem\logs`, including `prepare-*.log`,
   `service-baseline.log`, `install-*.log`, `last-install-error.txt` and any diagnostics ZIP.
3. Do not delete `C:\ProgramData\AttendanceSystem`, the PostgreSQL data directory, `secrets`, `config` or backups.
4. Rerun the last known-good installer to restore the binaries/configuration. If it reports missing credentials or
   configuration, restore the protected files from backup instead of deleting them or resetting the database.
5. Restore the verified pre-upgrade dump using the bundled PostgreSQL tools into the application database, for
   example:

   ```powershell
   $env:PGPASSWORD = '<protected superuser password>'
   & 'C:\AttendanceSystem\PostgreSQL\pgsql\bin\pg_restore.exe' `
     --clean --if-exists --no-owner `
     --host 127.0.0.1 --port <pg-port> --username postgres --dbname attendance `
     'C:\ProgramData\AttendanceSystem\backups\pre-upgrade\pre-upgrade-<stamp>-from-<old>.dump'
   Remove-Item Env:PGPASSWORD
   ```

   Prefer restoring into an isolated database first when validating; do not run this against a customer database
   without explicit authorization.
6. Employee photos and snapshots were never moved into Program Files; their ProgramData directories remain in place.
7. Start services only after PostgreSQL readiness and the restored health check pass.
8. Record the failed version, restored dump SHA-256, migration errors and evidence in the acceptance report.

The installer does not overwrite unrelated PostgreSQL installations or databases and does not silently change DNS,
DHCP, gateway, firewall or network-adapter configuration.

## Uninstall

The uninstaller — not the repair/upgrade installer — is the legitimate path that stops and removes the three
Attendance System service registrations, installed binaries, shortcuts and its own scoped firewall rule. It
**preserves all customer data by default**:

```
C:\ProgramData\AttendanceSystem\
  config\appsettings.Production.json
  secrets\owner-credential.hash
  secrets\postgres-superuser.txt
  secrets\database-password.txt
  secrets\device-credentials.key
  secrets\jwt.key
  PostgreSQL\data\
  employee_photos\
  attendance_snapshots\
  backups\pre-upgrade\
  logs\
```

Permanent deletion of this directory is a separate destructive action requiring explicit confirmation. It removes
the database, subscription/activation state, secrets and backups and cannot be undone without a separate backup.
