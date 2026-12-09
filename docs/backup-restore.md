# Backup and restore

## Automatic backups

The Worker runs `pg_dump --format=custom`, validates the archive with `pg_restore --list`, deletes failed or empty
dumps, applies retention, and records `LastBackupAt/Status/Path/Bytes/Error` in the settings table.
The schedule, directory and retention are configurable in **System settings** (default 23:00, `backups`, 30 days).

## Manual backup

**Diagnostics → Run backup** (administrator, requires a reason) invokes the same verified routine. The result is
written to the diagnostics page and the audit log.

## Restore (authorized maintenance only)

```powershell
# Stop the services first
Stop-Service AttendanceSystemWorker, AttendanceSystemApi
# Optional safety dump is written before anything is replaced
& "C:\AttendanceSystem\Setup\AttendanceSystem.Setup.exe" restore `
  --file "C:\ProgramData\AttendanceSystem\backups\attendance-YYYYMMDD-HHMMSS.dump" `
  --safety "C:\ProgramData\AttendanceSystem\backups\pre-restore.dump" --confirm
Start-Service AttendanceSystemApi, AttendanceSystemWorker
```

Restore always requires `--confirm`, writes a safety backup first, and refuses to run without a valid file.
Never restore over a customer database during development or testing.

## Encryption keys

Device credentials are encrypted with `C:\ProgramData\AttendanceSystem\secrets\device-credentials.key`.
Back up that key together with the database: without it, device credentials cannot be decrypted and must be re-entered.
The key is intentionally excluded from database dumps.
