#!/usr/bin/env bash
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
PGHOST="${PGHOST:-localhost}"
PGPORT="${PGPORT:-5432}"
PGUSER="${PGUSER:-${USER}}"
SUFFIX="$$_$(date +%s)"
SOURCE_DB="attendance_verify_backup_src_${SUFFIX}"
TARGET_DB="attendance_verify_backup_restore_${SUFFIX}"
WORK="$(mktemp -d "${TMPDIR:-/tmp}/attendance-backup-verify.XXXXXX")"

cleanup() {
  dropdb --if-exists "$SOURCE_DB" >/dev/null 2>&1 || true
  dropdb --if-exists "$TARGET_DB" >/dev/null 2>&1 || true
  rm -rf "$WORK"
}
trap cleanup EXIT

psql -d postgres -v ON_ERROR_STOP=1 -c "CREATE DATABASE \"$SOURCE_DB\"" >/dev/null
psql -d postgres -v ON_ERROR_STOP=1 -c "CREATE DATABASE \"$TARGET_DB\"" >/dev/null
SOURCE_CONN="Host=${PGHOST};Port=${PGPORT};Database=${SOURCE_DB};Username=${PGUSER}"
TARGET_CONN="Host=${PGHOST};Port=${PGPORT};Database=${TARGET_DB};Username=${PGUSER}"
SOURCE_PHOTOS="$WORK/source-photos/employee_photos"
TARGET_PHOTOS="$WORK/restored-photos/employee_photos"
SOURCE_SNAPSHOTS="$WORK/source-snapshots/attendance_snapshots"
TARGET_SNAPSHOTS="$WORK/restored-snapshots/attendance_snapshots"
mkdir -p "$SOURCE_PHOTOS" "$SOURCE_SNAPSHOTS" "$WORK/backups"

export ConnectionStrings__Default="$SOURCE_CONN"
dotnet run --project "$ROOT/tools/AttendanceSystem.Setup" -- migrate >/dev/null

EMP="$(uuidgen | tr '[:upper:]' '[:lower:]')"
NOTIFICATION="$(uuidgen | tr '[:upper:]' '[:lower:]')"
mkdir -p "$SOURCE_PHOTOS/$EMP"
cp "$ROOT/docs/screenshots/h072-02-latest-attendance-spotlight.png" "$SOURCE_PHOTOS/$EMP/verify.png"
SIZE="$(stat -f%z "$SOURCE_PHOTOS/$EMP/verify.png" 2>/dev/null || stat -c%s "$SOURCE_PHOTOS/$EMP/verify.png")"
psql -d "$SOURCE_DB" -v ON_ERROR_STOP=1 >/dev/null <<SQL
INSERT INTO employees (id, emp_code, full_name, status, photo_storage_key, photo_content_type, photo_size_bytes)
VALUES ('$EMP', 'VERIFY-1', 'Backup Verify Worker', 'active', '$EMP/verify.png', 'image/png', $SIZE);
INSERT INTO device_notifications (id, category, severity, title, message, created_at, dedup_key)
VALUES ('$NOTIFICATION', 'network_configuration_required', 'warning', 'Backup verification notification', 'Synthetic notification retained through backup and restore.', now(), 'backup-verify');
INSERT INTO app_discovery_settings (id, auto_discovery_enabled, scan_on_startup, scan_on_network_changes, periodic_discovery_enabled, periodic_interval_seconds, authorized_interface_ids, updated_at, last_scan_state, last_scan_result_count)
VALUES (1, true, true, true, false, 60, '[]', now(), 'Idle', 0) ON CONFLICT (id) DO NOTHING;
INSERT INTO app_settings (key, value, updated_at) VALUES ('BackupDirectory', '$WORK/backups', now())
ON CONFLICT (key) DO UPDATE SET value = EXCLUDED.value, updated_at = EXCLUDED.updated_at;
SQL

ConnectionStrings__Default="$SOURCE_CONN" EmployeePhotoStorage__Path="$SOURCE_PHOTOS" AttendanceSnapshotStorage__Path="$SOURCE_SNAPSHOTS" \
  dotnet run --project "$ROOT/tools/AttendanceSystem.Setup" -- backup >/dev/null
DUMP="$(find "$WORK/backups" -maxdepth 1 -name '*.dump' | head -1)"
[ -n "$DUMP" ] && [ -f "$DUMP.assets.zip" ]

python3 - "$DUMP" "$DUMP.assets.zip" <<'PY'
import hashlib, json, sys, zipfile
dump, archive = sys.argv[1], sys.argv[2]
with zipfile.ZipFile(archive) as z:
    manifest = json.loads(z.read("manifest.json"))
    assert manifest["Version"] == 1
    assert manifest["DumpFileName"].endswith(".dump")
    assert manifest["DumpBytes"] == len(open(dump, "rb").read())
    assert manifest["DumpSha256"].lower() == hashlib.sha256(open(dump, "rb").read()).hexdigest().lower()
    assert "employee_photos/" in "\n".join(z.namelist())
PY

ConnectionStrings__Default="$TARGET_CONN" EmployeePhotoStorage__Path="$TARGET_PHOTOS" AttendanceSnapshotStorage__Path="$TARGET_SNAPSHOTS" \
  dotnet run --project "$ROOT/tools/AttendanceSystem.Setup" -- restore --file "$DUMP" --confirm >/dev/null

psql -d "$TARGET_DB" -tAc "SELECT photo_storage_key FROM employees WHERE id = '$EMP'" | grep -q "$EMP/verify.png"
psql -d "$TARGET_DB" -tAc "SELECT count(*) FROM device_notifications WHERE id = '$NOTIFICATION'" | grep -qx '1'
psql -d "$TARGET_DB" -tAc "SELECT count(*) FROM app_discovery_settings WHERE id = 1" | grep -qx '1'
psql -d "$TARGET_DB" -tAc "SELECT count(*) FROM \"__EFMigrationsHistory\"" | grep -qx '10'
[ -f "$TARGET_PHOTOS/$EMP/verify.png" ]
cmp "$SOURCE_PHOTOS/$EMP/verify.png" "$TARGET_PHOTOS/$EMP/verify.png"

echo "PASS: database, manifest, employee photo, notification, discovery settings, and migration history restored into isolated target."
