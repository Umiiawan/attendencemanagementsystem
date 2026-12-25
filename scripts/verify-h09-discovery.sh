#!/usr/bin/env bash
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
PGHOST="${PGHOST:-localhost}"
PGPORT="${PGPORT:-5432}"
PGUSER="${PGUSER:-${USER}}"
API_PORT="${VERIFY_API_PORT:-5098}"
WEB_PORT="${VERIFY_WEB_PORT:-5184}"
DB="attendance_h09_verify_$$"
WORK="$(mktemp -d "${TMPDIR:-/tmp}/attendance-h09-verify.XXXXXX")"
PASSWORD="H09Verify-$(date +%s)-Aa1!"
VITE_CONFIG="$ROOT/frontend/.verify-h09-vite.config.mjs"
API_PID=""
WEB_PID=""
VITE_CONFIG_CREATED=0
DB_CREATED=0
TEST_SCRIPT="${1:-h09-discovery.mjs}"
# Deterministic scan cancellation for the discovery suite: a small test-only probe delay.
PROBE_DELAY=""
if [ "$TEST_SCRIPT" = "h09-discovery.mjs" ]; then PROBE_DELAY="200"; fi
if [ "$TEST_SCRIPT" = "h09-incomplete.mjs" ]; then PROBE_DELAY="5000"; fi

cleanup() {
  [ -n "$API_PID" ] && kill "$API_PID" >/dev/null 2>&1 || true
  [ -n "$WEB_PID" ] && kill "$WEB_PID" >/dev/null 2>&1 || true
  [ "$VITE_CONFIG_CREATED" = 1 ] && rm -f "$VITE_CONFIG" || true
  [ -f "$WORK/api.log" ] && cp "$WORK/api.log" /tmp/h09-verify-api.log 2>/dev/null || true
  [ "$DB_CREATED" = 1 ] && dropdb --if-exists "$DB" >/dev/null 2>&1 || true
  rm -rf "$WORK"
}
trap cleanup EXIT

for port in "$API_PORT" "$WEB_PORT"; do
  if lsof -tiTCP:"$port" -sTCP:LISTEN >/dev/null 2>&1; then
    echo "Verification port $port is occupied; choose an unused VERIFY_*_PORT." >&2
    exit 2
  fi
done
if [ -e "$VITE_CONFIG" ]; then
  echo "Existing verification Vite config must be preserved." >&2
  exit 2
fi

if ! psql -d postgres -tAc "select 1 from pg_database where datname='attendance_dev'" | grep -q 1; then
  echo "attendance_dev template database is required for a reproducible browser regression." >&2
  exit 2
fi
if ! command -v htpasswd >/dev/null 2>&1; then
  echo "htpasswd is required to create the temporary test administrator hash." >&2
  exit 2
fi

psql -d postgres -v ON_ERROR_STOP=1 -c "CREATE DATABASE \"$DB\" TEMPLATE attendance_dev" >/dev/null
DB_CREATED=1
CONN="Host=${PGHOST};Port=${PGPORT};Database=${DB};Username=${PGUSER}"
if [ -n "${PGPASSWORD:-}" ]; then CONN="${CONN};Password=${PGPASSWORD}"; fi
HASH="$(htpasswd -bnBC 11 '' "$PASSWORD" | tr -d '\n' | sed 's/^://')"
psql -d "$DB" -v ON_ERROR_STOP=1 >/dev/null <<SQL
UPDATE users SET password_hash = '$HASH', is_active = true WHERE username = 'e2e-admin';
INSERT INTO users (id, username, password_hash, role, full_name, is_active, created_at, token_version)
SELECT gen_random_uuid(), 'e2e-admin', '$HASH', 'admin', 'H09 Verification Administrator', true, now(), 1
WHERE NOT EXISTS (SELECT 1 FROM users WHERE username = 'e2e-admin');
SQL
ConnectionStrings__Default="$CONN" dotnet run --project "$ROOT/tools/AttendanceSystem.Setup" -- migrate >/dev/null
HWID="$(psql -d "$DB" -tAc "SELECT hwid FROM licenses WHERE status='active' ORDER BY activated_at DESC LIMIT 1" | tr -d '[:space:]')"
if [ -z "$HWID" ]; then
  echo "The attendance_dev template has no active license; refusal to weaken licensing in the browser harness." >&2
  exit 2
fi

dotnet build "$ROOT/src/AttendanceSystem.Api" --nologo -v q >/dev/null
ConnectionStrings__Default="$CONN" Jwt__Issuer="AttendanceSystem.H09Verify" Jwt__Audience="AttendanceSystem.H09Verify" \
Jwt__Key="H09VerifySigningKeyWithAtLeast32BytesForHS256!!" Jwt__ExpiryMinutes="480" \
License__HardwareId="$HWID" Cors__AllowedOrigins__0="http://127.0.0.1:${WEB_PORT}" \
EmployeePhotoStorage__Path="$WORK/photos/employee_photos" AttendanceSnapshotStorage__Path="$WORK/photos/attendance_snapshots" \
Security__DeviceCredentialKeyPath="$WORK/device-credentials.key" \
ASPNETCORE_ENVIRONMENT="Testing" \
ATTENDANCE_DISCOVERY_PROBE_DELAY_MS="$PROBE_DELAY" \
ASPNETCORE_URLS="http://127.0.0.1:${API_PORT}" \
  dotnet "$ROOT/src/AttendanceSystem.Api/bin/Debug/net8.0/AttendanceSystem.Api.dll" --contentRoot "$ROOT/src/AttendanceSystem.Api" >"$WORK/api.log" 2>&1 &
API_PID=$!
for _ in $(seq 1 60); do
  if curl -fsS "http://127.0.0.1:${API_PORT}/health" >/dev/null 2>&1; then break; fi
  sleep 1
done
curl -fsS "http://127.0.0.1:${API_PORT}/health" >/dev/null

VITE_CONFIG_CREATED=1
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
(cd "$ROOT/frontend" && exec node node_modules/vite/bin/vite.js --config "$VITE_CONFIG" >"$WORK/web.log" 2>&1) &
WEB_PID=$!
for _ in $(seq 1 60); do
  if curl -fsS "http://127.0.0.1:${WEB_PORT}/" >/dev/null 2>&1; then break; fi
  sleep 1
done
curl -fsS "http://127.0.0.1:${WEB_PORT}/" >/dev/null

cd "$ROOT/frontend"
E2E_BASE="http://127.0.0.1:${WEB_PORT}" E2E_API="http://127.0.0.1:${API_PORT}" E2E_DB_NAME="$DB" \
E2E_ADMIN_USER="e2e-admin" E2E_ADMIN_PASSWORD="$PASSWORD" \
  node "e2e/${TEST_SCRIPT}"
