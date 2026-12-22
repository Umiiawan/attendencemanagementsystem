#!/usr/bin/env bash
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
PGHOST="${PGHOST:-localhost}"
PGPORT="${PGPORT:-5432}"
PGUSER="${PGUSER:-${USER}}"
API_PORT="${WORKER_API_PORT:-5096}"
WEB_PORT="${WORKER_WEB_PORT:-5184}"
FIXTURE_PORT="${WORKER_FIXTURE_PORT:-14370}"
DB="attendance_worker_verify_$$"
WORK="$(mktemp -d "${TMPDIR:-/tmp}/attendance-worker-verify.XXXXXX")"
VITE_CONFIG="$ROOT/frontend/.verify-worker-vite.config.mjs"
PASSWORD="WorkerVerify-$(date +%s)-Aa1!"
API_PID=""
WEB_PID=""
FIXTURE_PID=""
WORKER_PID=""
NODE_PID=""

cleanup() {
  for pid in "$NODE_PID" "$WORKER_PID" "$WEB_PID" "$API_PID" "$FIXTURE_PID"; do
    [ -n "$pid" ] && kill "$pid" >/dev/null 2>&1 || true
  done
  for port in "$API_PORT" "$WEB_PORT" "$FIXTURE_PORT"; do
    pids="$(lsof -tiTCP:"$port" -sTCP:LISTEN 2>/dev/null || true)"
    [ -n "$pids" ] && kill $pids >/dev/null 2>&1 || true
  done
  rm -f "$VITE_CONFIG"
  dropdb --if-exists "$DB" >/dev/null 2>&1 || true
  rm -rf "$WORK"
}
trap cleanup EXIT

if ! psql -d postgres -tAc "select 1 from pg_database where datname='attendance_dev'" | grep -q 1; then
  echo "attendance_dev template database is required for the Worker verification harness." >&2
  exit 2
fi
psql -d postgres -v ON_ERROR_STOP=1 -c "CREATE DATABASE \"$DB\" TEMPLATE attendance_dev" >/dev/null
CONN="Host=${PGHOST};Port=${PGPORT};Database=${DB};Username=${PGUSER}"
if [ -n "${PGPASSWORD:-}" ]; then CONN="${CONN};Password=${PGPASSWORD}"; fi
HASH="$(htpasswd -bnBC 11 '' "$PASSWORD" | tr -d '\n' | sed 's/^://')"
psql -d "$DB" -v ON_ERROR_STOP=1 >/dev/null <<SQL
UPDATE users SET password_hash = '$HASH', is_active = true WHERE username = 'e2e-admin';
INSERT INTO users (id, username, password_hash, role, full_name, is_active, created_at, token_version)
SELECT gen_random_uuid(), 'e2e-admin', '$HASH', 'admin', 'Worker Verification Administrator', true, now(), 1
WHERE NOT EXISTS (SELECT 1 FROM users WHERE username = 'e2e-admin');
SQL
ConnectionStrings__Default="$CONN" dotnet run --project "$ROOT/tools/AttendanceSystem.Setup" -- migrate >/dev/null
HWID="$(psql -d "$DB" -tAc "SELECT hwid FROM licenses WHERE status='active' ORDER BY activated_at DESC LIMIT 1" | tr -d '[:space:]')"
if [ -z "$HWID" ]; then
  echo "The attendance_dev template has no active license; refusal to weaken licensing in the Worker harness." >&2
  exit 2
fi

dotnet build "$ROOT/src/AttendanceSystem.Api" --nologo -v q >/dev/null
dotnet build "$ROOT/src/AttendanceSystem.Worker" --nologo -v q >/dev/null
python3 "$ROOT/scripts/fixture_zkteco_server.py" --port "$FIXTURE_PORT" --employee-code FIX001 --punch-minutes-ago 0 >"$WORK/fixture.log" 2>&1 &
FIXTURE_PID=$!
sleep 1

ConnectionStrings__Default="$CONN" Jwt__Issuer="AttendanceSystem.WorkerVerify" Jwt__Audience="AttendanceSystem.WorkerVerify" \
Jwt__Key="WorkerVerifySigningKeyWithAtLeast32BytesForHS256!" Jwt__ExpiryMinutes="480" \
License__HardwareId="$HWID" Cors__AllowedOrigins__0="http://127.0.0.1:${WEB_PORT}" \
EmployeePhotoStorage__Path="$WORK/photos/employee_photos" AttendanceSnapshotStorage__Path="$WORK/photos/attendance_snapshots" \
ASPNETCORE_URLS="http://127.0.0.1:${API_PORT}" \
  dotnet run --project "$ROOT/src/AttendanceSystem.Api" --no-build >"$WORK/api.log" 2>&1 &
API_PID=$!
for _ in $(seq 1 60); do
  if curl -fsS "http://127.0.0.1:${API_PORT}/health" >/dev/null 2>&1; then break; fi
  sleep 1
done
curl -fsS "http://127.0.0.1:${API_PORT}/health" >/dev/null
TOKEN="$(curl -fsS -X POST "http://127.0.0.1:${API_PORT}/api/v1/auth/login" -H 'Content-Type: application/json' -d "{\"username\":\"e2e-admin\",\"password\":\"$PASSWORD\"}" | python3 -c 'import sys,json;print(json.load(sys.stdin)["token"])')"
EMP="$(curl -fsS -X POST "http://127.0.0.1:${API_PORT}/api/v1/employees" -H "Authorization: Bearer $TOKEN" -H 'Content-Type: application/json' -d '{"empCode":"FIX001","fullName":"Fixture Worker"}' | python3 -c 'import sys,json;print(json.load(sys.stdin)["id"])')"
curl -fsS -X POST "http://127.0.0.1:${API_PORT}/api/v1/employees/$EMP/photo" -H "Authorization: Bearer $TOKEN" \
  -F "file=@$ROOT/docs/screenshots/h072-02-latest-attendance-spotlight.png;type=image/png" >/dev/null
DEVICE="$(curl -fsS -X POST "http://127.0.0.1:${API_PORT}/api/v1/devices" -H "Authorization: Bearer $TOKEN" -H 'Content-Type: application/json' \
  -d "{\"name\":\"Fixture ZKTeco Terminal\",\"brand\":\"zkteco\",\"model\":\"TEST-FIXTURE\",\"ipAddress\":\"127.0.0.1\",\"port\":${FIXTURE_PORT},\"protocol\":\"tcp\",\"syncIntervalSeconds\":5,\"timeoutSeconds\":5}" | python3 -c 'import sys,json;print(json.load(sys.stdin)["id"])')"

cat > "$VITE_CONFIG" <<EOF
import { defineConfig } from 'vite';
import react from '@vitejs/plugin-react';
export default defineConfig({
  plugins: [react()],
  server: { host: '127.0.0.1', port: ${WEB_PORT}, proxy: {
    '/api': { target: 'http://127.0.0.1:${API_PORT}', changeOrigin: true },
    '/health': { target: 'http://127.0.0.1:${API_PORT}', changeOrigin: true },
    '/ws': { target: 'ws://127.0.0.1:${API_PORT}', ws: true, changeOrigin: true }
  } }
});
EOF
(cd "$ROOT/frontend" && exec npx vite --config "$VITE_CONFIG" >"$WORK/web.log" 2>&1) &
WEB_PID=$!
for _ in $(seq 1 60); do
  if curl -fsS "http://127.0.0.1:${WEB_PORT}/" >/dev/null 2>&1; then break; fi
  sleep 1
done
curl -fsS "http://127.0.0.1:${WEB_PORT}/" >/dev/null

READY="$WORK/browser-ready"
(cd "$ROOT/frontend" && E2E_BASE="http://127.0.0.1:${WEB_PORT}" E2E_ADMIN_USER="e2e-admin" E2E_ADMIN_PASSWORD="$PASSWORD" \
  E2E_READY_FILE="$READY" node e2e/h074-worker-attendance.mjs >"$WORK/browser.log" 2>&1) &
NODE_PID=$!
for _ in $(seq 1 90); do
  [ -f "$READY" ] && break
  sleep 1
done
[ -f "$READY" ]

ConnectionStrings__Default="$CONN" License__HardwareId="$HWID" \
EmployeePhotoStorage__Path="$WORK/photos/employee_photos" AttendanceSnapshotStorage__Path="$WORK/photos/attendance_snapshots" \
  dotnet run --project "$ROOT/src/AttendanceSystem.Worker" --no-build >"$WORK/worker.log" 2>&1 &
WORKER_PID=$!
for _ in $(seq 1 90); do
  if ! kill -0 "$NODE_PID" 2>/dev/null; then break; fi
  sleep 1
done
if ! wait "$NODE_PID"; then
  echo "--- browser log ---" >&2; cat "$WORK/browser.log" >&2
  echo "--- worker log ---" >&2; tail -80 "$WORK/worker.log" >&2
  echo "--- fixture log ---" >&2; tail -20 "$WORK/fixture.log" >&2
  exit 1
fi
NODE_PID=""
cat "$WORK/browser.log"

sleep 25
COUNT="$(psql -d "$DB" -tAc "SELECT count(*) FROM attendance_logs WHERE employee_id = '$EMP' AND device_id = '$DEVICE'" | tr -d '[:space:]')"
[ "$COUNT" = "1" ]
PROCESSED="$(psql -d "$DB" -tAc "SELECT count(*) FROM event_outbox WHERE event_type = 'AttendancePunchReceived' AND status = 'processed'" | tr -d '[:space:]')"
[ "$PROCESSED" -ge 1 ]
STATUS="$(psql -d "$DB" -tAc "SELECT status FROM devices WHERE id = '$DEVICE'" | tr -d '[:space:]')"
[ "$STATUS" = "online" ]
echo "PASS: Worker ingested a local ZKTeco fixture record, API outbox dispatched it, browser showed Fixture Worker with photo/verification without refresh, and duplicate syncs produced no duplicate attendance row."
