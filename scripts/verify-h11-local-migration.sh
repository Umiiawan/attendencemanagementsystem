#!/usr/bin/env bash
# H11.1 manual maintenance gate: only the protected local development database.
# Stop the existing API/Worker launcher and other database clients before running.
set -euo pipefail
umask 077
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$ROOT"
if [[ "${1:-}" == --help ]]; then
  echo 'Usage: bash scripts/verify-h11-local-migration.sh [--apply] (local attendance_dev only; stop all clients first)'
  exit 0
fi
[[ $# -le 1 && ( $# -eq 0 || "$1" == --apply ) ]] || exit 2
CONFIG="$ROOT/.config/launcher.env"
[[ -f "$CONFIG" && "$(stat -f %Lp "$CONFIG")" == 600 ]] || { echo 'Protected local launcher configuration required.' >&2; exit 2; }
set +x
set -a; source "$CONFIG"; set +a
# Deliberately accept only the known simple local development connection format.
# Do not reinterpret other connection strings or fall back to another database.
pattern='^Host=(localhost|127\.0\.0\.1);Port=([0-9]+);Database=attendance_dev;Username=([a-zA-Z0-9_.-]+)$'
[[ "${ConnectionStrings__Default:-}" =~ $pattern ]] || { echo 'Unexpected local DB connection format; stopping without changes.' >&2; exit 2; }
HOST="${BASH_REMATCH[1]}"; PORT="${BASH_REMATCH[2]}"; USERNAME="${BASH_REMATCH[3]}"
ORIGINAL="$ConnectionStrings__Default"
[[ "${#Jwt__Key}" -ge 32 ]] || { echo 'Protected development signing key missing.' >&2; exit 2; }
export DOTNET_ROOT=/opt/homebrew/opt/dotnet@8/libexec
export PATH="$DOTNET_ROOT:$PATH" DOTNET_CLI_HOME="$ROOT/.config/dotnet-home" DOTNET_NOLOGO=true DOTNET_CLI_TELEMETRY_OPTOUT=1
[[ "$(dotnet --version)" == 8.* ]] || { echo 'Compatible .NET 8 SDK required.' >&2; exit 2; }
export ASPNETCORE_ENVIRONMENT=Development DOTNET_ENVIRONMENT=Development PGCONNECT_TIMEOUT=5
unset PGSERVICE PGOPTIONS PGDATABASE
pg=( -h "$HOST" -p "$PORT" -U "$USERNAME" -w )
query() { psql "${pg[@]}" -X -At -v ON_ERROR_STOP=1 -d "$1" -c "$2"; }
quiet_dev() {
  [[ "$(query postgres "SELECT count(*) FROM pg_stat_activity WHERE datname='attendance_dev'")" == 0 ]] || { echo 'Stop all attendance_dev clients before maintenance.' >&2; exit 2; }
}
[[ "$(query attendance_dev 'SELECT current_database()')" == attendance_dev ]]
quiet_dev
WORK="$(mktemp -d "$ROOT/.config/h11-local.XXXXXXXX")"
DB="attendance_h111_$(date +%Y%m%d%H%M%S)_$$"
CREATED=0
cleanup() {
  if [[ "$CREATED" == 1 ]]; then dropdb "${pg[@]}" --if-exists "$DB" >>"$WORK/cleanup.log" 2>&1 || echo 'Isolated database cleanup failed; see protected cleanup.log.' >&2; fi
}
trap cleanup EXIT
trap 'exit 130' INT
trap 'exit 143' TERM
counts() {
  query "$1" 'SELECT (SELECT count(*) FROM employees), (SELECT count(*) FROM users), (SELECT count(*) FROM devices), (SELECT count(*) FROM licenses), (SELECT count(*) FROM attendance_logs);'
}
BASE_COUNTS="$(counts attendance_dev)"
query attendance_dev 'SELECT "MigrationId" FROM "__EFMigrationsHistory" ORDER BY "MigrationId";' > "$WORK/history-before.txt"
pg_dump "${pg[@]}" -Fc -f "$WORK/attendance_dev.dump" -d attendance_dev >"$WORK/backup.log" 2>&1
pg_restore -l "$WORK/attendance_dev.dump" > "$WORK/backup-toc.txt"
[[ -s "$WORK/attendance_dev.dump" && -s "$WORK/backup-toc.txt" ]]
echo "Protected backup created: $WORK/attendance_dev.dump"
createdb "${pg[@]}" -T template0 "$DB" >"$WORK/create.log" 2>&1
CREATED=1
pg_restore "${pg[@]}" --exit-on-error --no-owner --no-privileges -d "$DB" "$WORK/attendance_dev.dump" >"$WORK/restore.log" 2>&1
[[ "$(counts "$DB")" == "$BASE_COUNTS" ]]
query "$DB" 'SELECT "MigrationId" FROM "__EFMigrationsHistory" ORDER BY "MigrationId";' > "$WORK/clone-before.txt"
cmp -s "$WORK/history-before.txt" "$WORK/clone-before.txt"
dotnet build tools/AttendanceSystem.Setup -v q -m:1 -p:UseSharedCompilation=false >"$WORK/setup-build.log" 2>&1
setup() { ConnectionStrings__Default="$1" dotnet run --project tools/AttendanceSystem.Setup --no-build --no-launch-profile -- "$2"; }
CLONE="Host=$HOST;Port=$PORT;Database=$DB;Username=$USERNAME"
setup "$CLONE" migrate >"$WORK/clone-migrate.log" 2>&1
setup "$CLONE" database-status >"$WORK/clone-status.log" 2>&1
grep -qx 'Pending migrations: 0' "$WORK/clone-status.log"
[[ "$(counts "$DB")" == "$BASE_COUNTS" ]]
query "$DB" 'SELECT "MigrationId" FROM "__EFMigrationsHistory" ORDER BY "MigrationId";' > "$WORK/clone-after.txt"
grep -qx '20261225080721_H10EventSnapshots' "$WORK/clone-after.txt"
grep -qx '20261225074408_H095FleetManagement' "$WORK/clone-after.txt"
echo 'Restored development backup migrated successfully, zero pending migrations, core row counts preserved.'
if [[ "${1:-}" != --apply ]]; then echo 'Rehearsal only; development database unchanged.'; exit 0; fi
quiet_dev
[[ "$(counts attendance_dev)" == "$BASE_COUNTS" ]]
query attendance_dev 'SELECT "MigrationId" FROM "__EFMigrationsHistory" ORDER BY "MigrationId";' > "$WORK/current-before.txt"
cmp -s "$WORK/history-before.txt" "$WORK/current-before.txt"
setup "$ORIGINAL" migrate >"$WORK/dev-migrate.log" 2>&1
setup "$ORIGINAL" database-status >"$WORK/dev-status.log" 2>&1
grep -qx 'Pending migrations: 0' "$WORK/dev-status.log"
[[ "$(counts attendance_dev)" == "$BASE_COUNTS" ]]
query attendance_dev 'SELECT "MigrationId" FROM "__EFMigrationsHistory" ORDER BY "MigrationId";' > "$WORK/dev-after.txt"
cmp -s "$WORK/clone-after.txt" "$WORK/dev-after.txt"
echo "Local development migration verified. Evidence and retained backup: $WORK"
