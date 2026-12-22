#!/usr/bin/env bash
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
PGHOST="${PGHOST:-localhost}"
PGPORT="${PGPORT:-5432}"
PGUSER="${PGUSER:-${USER}}"
API_PORT="${VERIFY_API_PORT:-5097}"
WEB_PORT="${VERIFY_WEB_PORT:-5183}"
DB="attendance_browser_verify_$$"
WORK="$(mktemp -d "${TMPDIR:-/tmp}/attendance-browser-verify.XXXXXX")"
PASSWORD="BrowserVerify-$(date +%s)-Aa1!"
VITE_CONFIG="$ROOT/frontend/.verify-vite.config.mjs"
API_PID=""
WEB_PID=""

cleanup() {
  [ -n "$API_PID" ] && kill "$API_PID" >/dev/null 2>&1 || true
  [ -n "$WEB_PID" ] && kill "$WEB_PID" >/dev/null 2>&1 || true
  for port in "$API_PORT" "$WEB_PORT"; do
    pids="$(lsof -tiTCP:"$port" -sTCP:LISTEN 2>/dev/null || true)"
    [ -n "$pids" ] && kill $pids >/dev/null 2>&1 || true
  done
  rm -f "$VITE_CONFIG"
  dropdb --if-exists "$DB" >/dev/null 2>&1 || true
  rm -rf "$WORK"
}
trap cleanup EXIT

if ! psql -d postgres -tAc "select 1 from pg_database where datname='attendance_dev'" | grep -q 1; then
  echo "attendance_dev template database is required for a reproducible browser regression." >&2
  exit 2
fi
if ! command -v htpasswd >/dev/null 2>&1; then
  echo "htpasswd is required to create the temporary test administrator hash." >&2
  exit 2
fi

psql -d postgres -v ON_ERROR_STOP=1 -c "CREATE DATABASE \"$DB\" TEMPLATE attendance_dev" >/dev/null
CONN="Host=${PGHOST};Port=${PGPORT};Database=${DB};Username=${PGUSER}"
if [ -n "${PGPASSWORD:-}" ]; then CONN="${CONN};Password=${PGPASSWORD}"; fi
HASH="$(htpasswd -bnBC 11 '' "$PASSWORD" | tr -d '\n' | sed 's/^://')"
psql -d "$DB" -v ON_ERROR_STOP=1 >/dev/null <<SQL
UPDATE users SET password_hash = '$HASH', is_active = true WHERE username = 'e2e-admin';
INSERT INTO users (id, username, password_hash, role, full_name, is_active, created_at, token_version)
SELECT gen_random_uuid(), 'e2e-admin', '$HASH', 'admin', 'Release Verification Administrator', true, now(), 1
WHERE NOT EXISTS (SELECT 1 FROM users WHERE username = 'e2e-admin');
SQL
ConnectionStrings__Default="$CONN" dotnet run --project "$ROOT/tools/AttendanceSystem.Setup" -- migrate >/dev/null
HWID="$(psql -d "$DB" -tAc "SELECT hwid FROM licenses WHERE status='active' ORDER BY activated_at DESC LIMIT 1" | tr -d '[:space:]')"
if [ -z "$HWID" ]; then
  echo "The attendance_dev template has no active license; refusal to weaken licensing in the browser harness." >&2
  exit 2
fi

dotnet build "$ROOT/src/AttendanceSystem.Api" --nologo -v q >/dev/null
ConnectionStrings__Default="$CONN" Jwt__Issuer="AttendanceSystem.BrowserVerify" Jwt__Audience="AttendanceSystem.BrowserVerify" \
Jwt__Key="BrowserVerifySigningKeyWithAtLeast32BytesForHS256!" Jwt__ExpiryMinutes="480" \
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

cd "$ROOT/frontend"
E2E_BASE="http://127.0.0.1:${WEB_PORT}" E2E_API="http://127.0.0.1:${API_PORT}" E2E_DB_NAME="$DB" \
E2E_ADMIN_USER="e2e-admin" E2E_ADMIN_PASSWORD="$PASSWORD" \
E2E_TEST_PHOTO="$ROOT/docs/screenshots/h072-02-latest-attendance-spotlight.png" \
  node e2e/h074-regression.mjs
