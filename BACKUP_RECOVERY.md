# Backup and Recovery

## Automated backup configuration

The Windows Worker invokes `pg_dump` with PostgreSQL's custom archive format. The default schedule is 23:00 local time, output directory is `backups/` under the Worker content directory, and retention is 30 days. Configure with:

- `Worker__BackupCron` — Cronos five-field schedule, default `0 23 * * *`.
- `Worker__BackupDirectory` — relative to the Worker directory or an absolute protected path.
- `Worker__BackupRetentionDays` — number of days to retain, default `30`.
- `ConnectionStrings__Default` — source database connection. Passwords are passed to `pg_dump` through `PGPASSWORD` and are not included in command-line arguments or logs.

Install PostgreSQL client tools for the server version and ensure both `pg_dump` and `pg_restore` are on the Windows Service account's `PATH`. The Worker checks the archive is non-empty and validates it with `pg_restore --list` before logging success or applying retention cleanup. A failed dump or validation is removed and leaves prior backups untouched. It skips safely if `pg_dump` is unavailable and logs failures without stopping future schedules.

## Backup verification

1. Monitor Worker logs for the `PostgreSQL backup created and verified` event and confirm the archive exists, is non-empty, and has a plausible size.
2. Copy backups to a separate protected host or backup system; local retention alone does not protect against host loss.
3. Periodically verify an archive with `pg_restore --list <backup.dump>`.
4. Perform scheduled restore drills into an isolated database and verify row counts, application startup, attendance history, and license data.
5. Retain restore logs and record the tested backup date and recovery duration.

## Restore procedure

1. Stop the API and Worker or otherwise prevent writes during the recovery window.
2. Preserve the failed database for investigation and create a clean target database with the intended owner/permissions.
3. Restore the custom archive using a compatible PostgreSQL client, for example:

   ```sh
   pg_restore --clean --if-exists --no-owner --dbname="Host=localhost;Database=attendance_restore;Username=restore_user" attendance-YYYYMMDD-HHMMSS.dump
   ```

   If your `pg_restore` build does not accept a connection string as `--dbname`, use `--host`, `--port`, `--username`, and `--dbname` options individually and supply credentials through a protected `.pgpass` file or interactive prompt.
4. Verify schema and data, then point the API and Worker at the restored database and start services in a controlled order.
5. Check `/health`, authentication, attendance queries, door/device listings, license status, and worker logs before returning to normal operations.

## Recovery and licensing

Restore the database and vendor license file/application configuration from separately protected sources. A database restore does not restore server environment secrets or private keys. Never restore or copy the vendor private signing key to a customer host. If machine identity changed or the license is no longer valid, capture the current hardware ID and submit a renewal request through the application; the vendor issues a replacement license using its private signing key.

## Recovery ownership

Choose and document an RPO/RTO with the system owner, protect backup files at rest and in transit, restrict restore permissions, and run restore drills before production rollout. This project does not configure off-host replication or backup encryption; add those controls in the deployment environment.
