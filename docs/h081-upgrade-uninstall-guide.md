# Attendance System — upgrade, recovery and uninstall guide (H08.1)

## Upgrade and repair safety

The installer is designed to detect an existing installation. Before applying migrations, it:

1. Stops existing Attendance System API/Worker services safely.
2. Reuses the existing PostgreSQL cluster and protected credentials; it never recreates an existing data directory.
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

Same-version repair/upgrade is exercised by the Windows acceptance workflow. **Cross-version upgrade from an actual
previously shipped installer remains a release gate** and must be tested with that installer artifact.

**Binary rollback limitation:** Inno Setup replaces the application files before it starts the installer helper, and
the installer does not keep a copy of the previous binaries. If the helper fails before migrations (for example
during pre-upgrade backup verification), the database, secrets, employee photos, snapshots and backups remain intact,
but the old application binaries are no longer available for automatic rollback. Run the last known-good installer
again to restore them; the installer itself cannot roll back binaries.

## Recovery procedure if an upgrade fails

1. Stop `AttendanceSystemApi` and `AttendanceSystemWorker`; stop `AttendanceSystemPostgres` if it is running.
2. Preserve the failed logs under `C:\ProgramData\AttendanceSystem\logs`.
3. Do not delete `C:\ProgramData\AttendanceSystem` or the PostgreSQL data directory.
4. Reinstall the last known-good installer to restore the binaries/configuration if needed.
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

The uninstaller stops and removes only the three Attendance System services, installed binaries, shortcuts and its
own scoped firewall rule. It **preserves all customer data by default**:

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
