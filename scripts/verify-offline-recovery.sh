#!/usr/bin/env bash
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
PGHOST="${PGHOST:-localhost}"
PGPORT="${PGPORT:-5432}"
PGUSER="${PGUSER:-${USER}}"
FIXTURE_PORT="${RECOVERY_FIXTURE_PORT:-14371}"
DB="attendance_recovery_verify_$$"
WORK="$(mktemp -d "${TMPDIR:-/tmp}/attendance-recovery-verify.XXXXXX")"
FIXTURE_PID=""
WORKER_PID=""

cleanup() {
  [ -n "$WORKER_PID" ] && kill "$WORKER_PID" >/dev/null 2>&1 || true
  [ -n "$FIXTURE_PID" ] && kill "$FIXTURE_PID" >/dev/null 2>&1 || true
  pids="$(lsof -tiTCP:"$FIXTURE_PORT" -sTCP:LISTEN 2>/dev/null || true)"
  [ -n "$pids" ] && kill $pids >/dev/null 2>&1 || true
  dropdb --if-exists "$DB" >/dev/null 2>&1 || true
  rm -rf "$WORK"
}
trap cleanup EXIT

if ! psql -d postgres -tAc "select 1 from pg_database where datname='attendance_dev'" | grep -q 1; then
  echo "attendance_dev template database is required for the recovery harness." >&2
  exit 2
fi
psql -d postgres -v ON_ERROR_STOP=1 -c "CREATE DATABASE \"$DB\" TEMPLATE attendance_dev" >/dev/null
CONN="Host=${PGHOST};Port=${PGPORT};Database=${DB};Username=${PGUSER}"
if [ -n "${PGPASSWORD:-}" ]; then CONN="${CONN};Password=${PGPASSWORD}"; fi
ConnectionStrings__Default="$CONN" dotnet run --project "$ROOT/tools/AttendanceSystem.Setup" -- migrate >/dev/null
HWID="$(psql -d "$DB" -tAc "SELECT hwid FROM licenses WHERE status='active' ORDER BY activated_at DESC LIMIT 1" | tr -d '[:space:]')"
[ -n "$HWID" ]
EMP="$(psql -d "$DB" -tAc "insert into employees(id, emp_code, full_name, status) values (gen_random_uuid(), 'FIX001', 'Fixture Worker', 'active') returning id" | head -1)"
sql() { psql -d "$DB" -tAc "$1" | tr -d '[:space:]'; }

wait_for() {
  local sql_query="$1" expected="$2" attempts="${3:-40}"
  for _ in $(seq 1 "$attempts"); do
    if [ "$(sql "$sql_query")" = "$expected" ]; then return 0; fi
    sleep 1
  done
  return 1
}

printf 'FIX001,10,3,0\n' > "$WORK/records.txt"
REFERENCE="$(date -u +%Y-%m-%dT%H:%M:%S)"
python3 "$ROOT/scripts/fixture_zkteco_server.py" --port "$FIXTURE_PORT" --records-file "$WORK/records.txt" --reference-now "$REFERENCE" >"$WORK/fixture1.log" 2>&1 &
FIXTURE_PID=$!
sleep 1
DEVICE="$(psql -d "$DB" -tAc "insert into devices(id,name,brand,ip_address,port,protocol,status,config_json,is_enabled,consecutive_failures,sync_interval_seconds,timeout_seconds) values (gen_random_uuid(),'Fixture ZKTeco Terminal','zkteco','127.0.0.1',$FIXTURE_PORT,'tcp','offline','{}',true,0,5,3) returning id" | head -1)"
APP_ENV=(ConnectionStrings__Default="$CONN" License__HardwareId="$HWID" EmployeePhotoStorage__Path="$WORK/photos/employee_photos" AttendanceSnapshotStorage__Path="$WORK/photos/attendance_snapshots")
env "${APP_ENV[@]}" dotnet run --project "$ROOT/src/AttendanceSystem.Worker" --no-build >"$WORK/worker1.log" 2>&1 &
WORKER_PID=$!
wait_for "select count(*) from attendance_logs where device_id='$DEVICE' and employee_id='$EMP'" 1 40
[ "$(sql "select status from devices where id='$DEVICE'")" = "online" ]

# Disconnect the fixture and confirm the device records an offline/error state.
kill "$FIXTURE_PID"; FIXTURE_PID=""
wait_for "select case when status='error' then 'error' else status end from devices where id='$DEVICE'" "error" 40

# Reconnect with the original record plus one new missing attendance record.
printf 'FIX001,10,3,0\nFIX001,1,1,0\n' > "$WORK/records.txt"
python3 "$ROOT/scripts/fixture_zkteco_server.py" --port "$FIXTURE_PORT" --records-file "$WORK/records.txt" --reference-now "$REFERENCE" >"$WORK/fixture2.log" 2>&1 &
FIXTURE_PID=$!
sleep 1
wait_for "select count(*) from attendance_logs where device_id='$DEVICE' and employee_id='$EMP'" 2 40
[ "$(sql "select status from devices where id='$DEVICE'")" = "online" ]
[ -n "$(sql "select coalesce(sync_cursor,'') from devices where id='$DEVICE'")" ]

# Restart the Worker and confirm durable checkpoint/resume without duplicating records.
kill "$WORKER_PID"; WORKER_PID=""
sleep 1
env "${APP_ENV[@]}" dotnet run --project "$ROOT/src/AttendanceSystem.Worker" --no-build >"$WORK/worker2.log" 2>&1 &
WORKER_PID=$!
sleep 22
[ "$(sql "select count(*) from attendance_logs where device_id='$DEVICE' and employee_id='$EMP'")" = "2" ]
[ "$(sql "select status from devices where id='$DEVICE'")" = "online" ]

echo "PASS: offline failure, reconnect recovery of one new record, duplicate suppression, and Worker restart from durable checkpoint."
