#!/usr/bin/env bash
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
PGHOST="${PGHOST:-localhost}"
PGPORT="${PGPORT:-5432}"
PGUSER="${PGUSER:-${USER}}"
API_PORT="${PERF_API_PORT:-5098}"
DB="attendance_perf_verify_$$"
WORK="$(mktemp -d "${TMPDIR:-/tmp}/attendance-perf-verify.XXXXXX")"
API_PID=""

cleanup() {
  [ -n "$API_PID" ] && kill "$API_PID" >/dev/null 2>&1 || true
  pids="$(lsof -tiTCP:"$API_PORT" -sTCP:LISTEN 2>/dev/null || true)"
  [ -n "$pids" ] && kill $pids >/dev/null 2>&1 || true
  dropdb --if-exists "$DB" >/dev/null 2>&1 || true
  rm -rf "$WORK"
}
trap cleanup EXIT

if ! psql -d postgres -tAc "select 1 from pg_database where datname='attendance_dev'" | grep -q 1; then
  echo "attendance_dev template database is required for the performance harness." >&2
  exit 2
fi
psql -d postgres -v ON_ERROR_STOP=1 -c "CREATE DATABASE \"$DB\" TEMPLATE attendance_dev" >/dev/null
CONN="Host=${PGHOST};Port=${PGPORT};Database=${DB};Username=${PGUSER}"
if [ -n "${PGPASSWORD:-}" ]; then CONN="${CONN};Password=${PGPASSWORD}"; fi
HASH="$(htpasswd -bnBC 11 '' 'PerfVerify9!aA' | tr -d '\n' | sed 's/^://')"
psql -d "$DB" -v ON_ERROR_STOP=1 >/dev/null <<SQL
UPDATE users SET password_hash = '$HASH', is_active = true WHERE username = 'e2e-admin';
INSERT INTO users (id, username, password_hash, role, full_name, is_active, created_at, token_version)
SELECT gen_random_uuid(), 'e2e-admin', '$HASH', 'admin', 'Performance Administrator', true, now(), 1
WHERE NOT EXISTS (SELECT 1 FROM users WHERE username = 'e2e-admin');
SQL
ConnectionStrings__Default="$CONN" dotnet run --project "$ROOT/tools/AttendanceSystem.Setup" -- migrate >/dev/null

EMP="$(psql -d "$DB" -tAc "select id from employees limit 1")"
DEVICE="$(psql -d "$DB" -tAc "select id from devices limit 1")"
if [ -z "$DEVICE" ]; then
  DEVICE="$(psql -d "$DB" -tAc "insert into devices(id,name,brand,ip_address,port,protocol,status,config_json,is_enabled,consecutive_failures) values (gen_random_uuid(),'Perf Device 01','hikvision','192.168.200.1',8000,'isapi','offline','{}',true,0) returning id" | head -1)"
fi
psql -d "$DB" -v ON_ERROR_STOP=1 >/dev/null <<SQL
INSERT INTO devices(id,name,brand,ip_address,port,protocol,status,config_json,is_enabled,consecutive_failures)
SELECT gen_random_uuid(), 'Perf Device ' || lpad(g::text, 2, '0'), 'hikvision', '192.168.200.' || (g + 1), 8000, 'isapi', 'offline', '{}', true, 0
FROM generate_series(1, 50) g
ON CONFLICT DO NOTHING;
INSERT INTO attendance_logs(id, employee_id, device_id, punch_time, verification_type, direction, is_processed, event_key)
SELECT gen_random_uuid(), '$EMP'::uuid, '$DEVICE'::uuid, now() - (g || ' minutes')::interval, 'face',
       CASE WHEN g % 2 = 0 THEN 'in' ELSE 'out' END, true, 'perf-' || g
FROM generate_series(1, 10000) g;
INSERT INTO attendance_summaries(id, employee_id, date, first_in, last_out, total_work_minutes, total_break_minutes, late_minutes, early_out_minutes, overtime_minutes, status, computed_at)
SELECT gen_random_uuid(), '$EMP'::uuid, current_date - g, now() - interval '8 hours', now() - interval '30 minutes', 480, 0, 0, 0, 0, 'present', now()
FROM generate_series(0, 364) g
ON CONFLICT (employee_id, date) DO NOTHING;
SQL

HWID="$(psql -d "$DB" -tAc "SELECT hwid FROM licenses WHERE status='active' ORDER BY activated_at DESC LIMIT 1" | tr -d '[:space:]')"
dotnet build "$ROOT/src/AttendanceSystem.Api" --nologo -v q >/dev/null
START="$(python3 -c 'import time; print(time.time())')"
ConnectionStrings__Default="$CONN" Jwt__Issuer='AttendanceSystem.Perf' Jwt__Audience='AttendanceSystem.Perf' \
Jwt__Key='PerformanceSigningKeyWithAtLeast32BytesForHS256!!' Jwt__ExpiryMinutes='480' License__HardwareId="$HWID" \
Cors__AllowedOrigins__0='http://127.0.0.1:5199' EmployeePhotoStorage__Path="$WORK/photos/employee_photos" \
AttendanceSnapshotStorage__Path="$WORK/photos/attendance_snapshots" ASPNETCORE_URLS="http://127.0.0.1:${API_PORT}" \
  dotnet run --project "$ROOT/src/AttendanceSystem.Api" --no-build >"$WORK/api.log" 2>&1 &
API_PID=$!
for _ in $(seq 1 120); do
  if curl -fsS "http://127.0.0.1:${API_PORT}/health" >/dev/null 2>&1; then break; fi
  sleep 0.25
done
END="$(python3 -c 'import time; print(time.time())')"
STARTUP="$(python3 -c "print(round($END-$START, 3))")"
TOKEN="$(curl -fsS -X POST "http://127.0.0.1:${API_PORT}/api/v1/auth/login" -H 'Content-Type: application/json' -d '{"username":"e2e-admin","password":"PerfVerify9!aA"}' | python3 -c 'import sys,json;print(json.load(sys.stdin)["token"])')"

measure() {
  local label="$1" url="$2"
  local values=()
  for _ in 1 2 3; do
    values+=("$(curl -sS -o /dev/null -w '%{http_code} %{time_total}' -H "Authorization: Bearer $TOKEN" "http://127.0.0.1:${API_PORT}${url}")")
  done
  echo "$label | ${values[*]}"
}

echo "environment: $(sw_vers -productName 2>/dev/null || uname -s) $(uname -m), .NET $(dotnet --version), PostgreSQL $(psql --version)"
echo "api_startup_seconds | $STARTUP"
echo "api_rss_kb | $(ps -o rss= -p "$(lsof -tiTCP:${API_PORT} -sTCP:LISTEN | head -1)" | tr -d ' ')"
measure "devices_list_50 |" "/api/v1/devices?page=1&pageSize=100"
measure "attendance_dashboard_7d |" "/api/v1/attendance/dashboard?from=$(date -v-6d +%F 2>/dev/null || date -d '6 days ago' +%F)&to=$(date +%F)"
measure "attendance_logs_10k |" "/api/v1/attendance/logs?page=1&pageSize=25"
measure "attendance_monthly |" "/api/v1/attendance/monthly?year=$(date +%Y)&month=$(date +%-m 2>/dev/null || date +%m)"
measure "employees_list |" "/api/v1/employees?page=1&pageSize=25"

psql -d "$DB" -v ON_ERROR_STOP=1 >/dev/null <<SQL
INSERT INTO attendance_logs(id, employee_id, device_id, punch_time, verification_type, direction, is_processed, event_key)
SELECT gen_random_uuid(), '$EMP'::uuid, '$DEVICE'::uuid, now() - (g || ' minutes')::interval, 'face',
       CASE WHEN g % 2 = 0 THEN 'in' ELSE 'out' END, true, 'perf-' || g
FROM generate_series(10001, 100000) g;
SQL
measure "attendance_logs_100k |" "/api/v1/attendance/logs?page=1&pageSize=25"
measure "attendance_logs_100k_date |" "/api/v1/attendance/logs?date=$(date +%F)&page=1&pageSize=25"
echo "api_rss_kb_after_100k | $(ps -o rss= -p "$(lsof -tiTCP:${API_PORT} -sTCP:LISTEN | head -1)" | tr -d ' ')"
