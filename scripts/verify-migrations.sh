#!/usr/bin/env bash
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
PGHOST="${PGHOST:-localhost}"
PGPORT="${PGPORT:-5432}"
PGUSER="${PGUSER:-${USER}}"
UPGRADE_DB="attendance_migration_upgrade_$$"
FRESH_DB="attendance_migration_fresh_$$"
WORK="$(mktemp -d "${TMPDIR:-/tmp}/attendance-migration-verify.XXXXXX")"

cleanup() {
  dropdb --if-exists "$UPGRADE_DB" >/dev/null 2>&1 || true
  dropdb --if-exists "$FRESH_DB" >/dev/null 2>&1 || true
  rm -rf "$WORK"
}
trap cleanup EXIT

if ! psql -d postgres -tAc "select 1 from pg_database where datname='attendance_dev'" | grep -q 1; then
  echo "attendance_dev populated baseline database is required for the migration harness." >&2
  exit 2
fi
BASE_COUNT="$(psql -d attendance_dev -tAc 'select count(*) from "__EFMigrationsHistory"' | tr -d '[:space:]')"
if [ "$BASE_COUNT" -ge 10 ]; then
  echo "attendance_dev must be a pre-H07.3 populated baseline (expected 8 migrations, found $BASE_COUNT)." >&2
  exit 2
fi
psql -d postgres -v ON_ERROR_STOP=1 -c "CREATE DATABASE \"$UPGRADE_DB\" TEMPLATE attendance_dev" >/dev/null
psql -d postgres -v ON_ERROR_STOP=1 -c "CREATE DATABASE \"$FRESH_DB\"" >/dev/null
CONN_UPGRADE="Host=${PGHOST};Port=${PGPORT};Database=${UPGRADE_DB};Username=${PGUSER}"
CONN_FRESH="Host=${PGHOST};Port=${PGPORT};Database=${FRESH_DB};Username=${PGUSER}"
if [ -n "${PGPASSWORD:-}" ]; then
  CONN_UPGRADE="${CONN_UPGRADE};Password=${PGPASSWORD}"
  CONN_FRESH="${CONN_FRESH};Password=${PGPASSWORD}"
fi

before() { psql -d "$UPGRADE_DB" -tAc "$1" | tr -d '[:space:]'; }
EMPLOYEES_BEFORE="$(before 'select count(*) from employees')"
USERS_BEFORE="$(before 'select count(*) from users')"
DEVICES_BEFORE="$(before 'select count(*) from devices')"
LICENSES_BEFORE="$(before 'select count(*) from licenses')"

ConnectionStrings__Default="$CONN_UPGRADE" dotnet run --project "$ROOT/tools/AttendanceSystem.Setup" -- migrate >/dev/null
ConnectionStrings__Default="$CONN_FRESH" dotnet run --project "$ROOT/tools/AttendanceSystem.Setup" -- migrate >/dev/null

[ "$(before 'select count(*) from employees')" = "$EMPLOYEES_BEFORE" ]
[ "$(before 'select count(*) from users')" = "$USERS_BEFORE" ]
[ "$(before 'select count(*) from devices')" = "$DEVICES_BEFORE" ]
[ "$(before 'select count(*) from licenses')" = "$LICENSES_BEFORE" ]
[ "$(before 'select count(*) from "__EFMigrationsHistory"')" = "10" ]
[ "$(psql -d "$FRESH_DB" -tAc 'select count(*) from "__EFMigrationsHistory"' | tr -d '[:space:]')" = "10" ]
[ "$(before "select count(*) from information_schema.columns where table_name='employees' and column_name in ('photo_storage_key','photo_content_type','photo_size_bytes')")" = "3" ]
[ "$(before "select count(*) from information_schema.tables where table_name in ('app_discovery_settings','app_image_privacy_settings','attendance_snapshots','device_notifications','device_notification_reads')")" = "5" ]
[ "$(before "select count(*) from pg_indexes where tablename in ('device_notifications','device_notification_reads','attendance_snapshots')")" -ge 6 ]
[ "$(before "select count(*) from information_schema.table_constraints where constraint_type='FOREIGN KEY' and table_name in ('device_notifications','device_notification_reads','attendance_snapshots')")" -ge 3 ]
[ "$(psql -d "$FRESH_DB" -tAc "select count(*) from information_schema.columns where table_name='employees' and column_name in ('photo_storage_key','photo_content_type','photo_size_bytes')" | tr -d '[:space:]')" = "3" ]

echo "PASS: fresh migration and populated-baseline upgrade both reached 10 migrations, preserved existing rows, and created photo columns, new tables, indexes and foreign keys."
