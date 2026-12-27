# Backup and restore

## Automatic backups

The Worker runs `pg_dump --format=custom`, decodes the archive with `pg_restore`, discards failed or empty
dumps, applies retention, and records `LastBackupAt/Status/Path/Bytes/Error` in the settings table.
The schedule, directory and retention are configurable in **System settings** (default 23:00, `backups`, 30 days).

## Manual backup

**Diagnostics → Run backup** (administrator, requires a reason) invokes the same verified routine. The result is
written to the diagnostics page and the audit log.

## Restore (authorized maintenance only)

```powershell
# Stop the services first
Stop-Service AttendanceSystemWorker, AttendanceSystemApi
# Mandatory new safety dump is written and checked before anything is replaced
& "C:\AttendanceSystem\Setup\AttendanceSystem.Setup.exe" restore `
  --file "C:\ProgramData\AttendanceSystem\backups\attendance-YYYYMMDD-HHMMSS.dump" `
  --safety "C:\ProgramData\AttendanceSystem\backups\pre-restore.dump" --confirm
# Only after successful restore and independent validation:
Start-Service AttendanceSystemApi, AttendanceSystemWorker
```

Restore always requires `--confirm`, a new `--safety` path, and a matching media sidecar (or explicitly acknowledged legacy database-only recovery).
Never restore over a customer database during development or testing.

## Encryption keys

Device credentials are encrypted with `C:\ProgramData\AttendanceSystem\secrets\device-credentials.key`.
Back up that key together with the database: without it, device credentials cannot be decrypted and must be re-entered.
The key is intentionally excluded from database dumps.

> H12.6 safety update (2026-12-27): the restore policy and current acceptance limitations in
> [H12.6 backup and restore acceptance](h12-backup-restore-acceptance.md) supersede the earlier
> optional-safety example. Matching sidecar is required for a complete restore; a new safety dump
> is mandatory, and legacy database-only recovery requires explicit acknowledgement. Do not
> restart services after a failed restore. The application does not encrypt backup archives.

## H12.7A — versioned authenticated backup container (supersedes plaintext creation commands above)

New manual/Worker/Setup backups create one `attendance-*.dump.enc` file containing the PostgreSQL custom dump and paired media ZIP (including existing manifest). AES-256-GCM, 1 MiB ordered records, HKDF-SHA256 independent per-container key with secure 32-byte random salt, indexed 96-bit nonces, authenticated version/header/lengths/sequence and mandatory terminal tag. Decryption validates the complete container and existing dump/media manifest in owner-only staging **before** target mutation. Wrong/missing/malformed keys, altered/truncated/trailing archives fail closed; no plaintext publication fallback. Legacy backups never automatically expire/delete; the existing retention field is retained for API compatibility but disabled in UI. Manually manage capacity under authorized retention procedures. Installer pre-upgrade raw dumps are a separate legacy mechanism: they remain unencrypted by application format, so use verified encrypted protected storage for them; Windows upgrade/runtime acceptance remains pending.

**Provisioning (future authorized operator action only):** configure `Backup:EncryptionKeyPath` (environment `Backup__EncryptionKeyPath`) identically for API, Worker and Setup, outside the archive root/web root. Default is `backup-encryption.key` beside the owner hash. On a new installation, explicitly run `AttendanceSystem.Setup backup-key create --confirm-new-key`; generation is exclusive, no overwrite; never use this as a missing-key recovery procedure. `backup-key check` checks readable versioned file and checksum, not correspondence to any archive. File contains version magic, 32 random key bytes and corruption-detection checksum; copy exact file to external encrypted owner-controlled storage, physically separate from backup files. Never disclose key bytes, use command arguments containing key material, or store the key with archives. Restrictive Unix modes and Windows ACL allowlisting (SYSTEM, Administrators, LocalService) used; verify Windows effective service ACLs before deployment. Backups fail with a missing/inaccessible/malformed key and do not silently generate replacements. Preserve a copy of the original key for every archive generation. A structurally valid wrong key is detected by archive AEAD authentication. No key rotation protocol implemented.

**Restore:** with separately retrieved exact key installed in private key storage, supported target DB and configured media roots, explicitly stopped target services and owner authorization, create a new private safety directory and select a new safety path:
```bash
AttendanceSystem.Setup restore --file /protected/attendance-example.dump.enc --safety /protected-safety/target-safety.dump.enc --confirm
```
Actual executable name/target configuration depend on installation; never execute this against a live installation without separate approval. The mandatory database-only safety dump is also encrypted/authenticated before pg_restore; encrypting it does not include current target media, which must be separately protected before restore. Legacy unencrypted dump/sidecar restore remains deliberately supported via `--allow-legacy-plaintext`; add `--database-only` only for intentional DB-only input (including encrypted safety archives). Old plaintext inputs are copied privately and validated before existing restore logic. No plaintext archive is automatically converted/deleted. Legacy restore requires an encryption key for the new safety backup.

Restore on an authorized replacement computer requires the exact external key file with restrictive permissions, correct DB/media paths, separately protected device encryption key, other config/credentials and owner license reconciliation. Backup encryption does not grant a machine-bound license or restore external license integrity state. Quiesce source for consistent database/media snapshots; staging temporarily holds plaintext dump/media (owner-only, cleanup in finally); use encrypted local volume for hard-kill/power-loss remnants and securely inspect/remove abandoned `.incomplete-*` staging only after verifying no live operation. Encryption is not secure erasure, rollback protection for old authentic archives, OS/root tamper resistance or atomic cross-resource restore.
