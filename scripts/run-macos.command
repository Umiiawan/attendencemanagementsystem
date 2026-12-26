#!/bin/bash
# AAA Attendance Management System — macOS development/demo launcher.
# This is NOT the Windows customer production installer and must not be used as one.
# Double-click from Finder after the one-time development configuration (repo .config).
set -uo pipefail
cd "$(dirname "$0")/.."
ROOT="$(pwd)"
CONFIG="${ATTENDANCE_LAUNCHER_CONFIG:-$ROOT/.config/launcher.env}"
LOG_DIR="$ROOT/.config/logs"
mkdir -p "$LOG_DIR"; chmod 700 "$ROOT/.config" "$LOG_DIR" 2>/dev/null || true
STOPPING=0
API_PID=""
WORKER_PID=""
PORT=""

notify() {
  /usr/bin/osascript -e "display dialog \"$1\" buttons {\"OK\"} default button 1 with title \"AAA Attendance\"" >/dev/null 2>&1 || true
}
warn() { echo "WARNING: $*" >&2; }
fail() { echo "ERROR: $*" >&2; notify "Attendance System could not start: $*"; read -r -p "Press Enter to close…" _; exit 1; }
trap 'shutdown' INT TERM

cleanup_processes() {
  [ -n "$API_PID" ] && kill "$API_PID" 2>/dev/null || true
  [ -n "$WORKER_PID" ] && kill "$WORKER_PID" 2>/dev/null || true
  API_PID=""
  WORKER_PID=""
  wait 2>/dev/null || true
}

shutdown() {
  [ "$STOPPING" = 1 ] && return
  STOPPING=1
  echo
  echo "Stopping AAA Attendance API and Worker…"
  cleanup_processes
  echo "Stopped."
  exit 0
}

# 1. .NET 8 SDK detection. An installed SDK is preferred; /tmp is only a development fallback.
DOTNET_BIN=""
SDK_VERSION=""
for candidate in \
  "${DOTNET_ROOT:+$DOTNET_ROOT/dotnet}" \
  /opt/homebrew/opt/dotnet@8/libexec/dotnet \
  /usr/local/opt/dotnet@8/libexec/dotnet \
  "$(command -v dotnet 2>/dev/null || true)" \
  /usr/local/share/dotnet/dotnet \
  /opt/homebrew/opt/dotnet/libexec/dotnet \
  "$HOME/.dotnet/dotnet" \
  /tmp/dotnet-sdk/dotnet; do
  if [ -n "$candidate" ] && [ -x "$candidate" ]; then
    version="$("$candidate" --version 2>/dev/null || true)"
    case "$version" in
      8.*) DOTNET_BIN="$candidate"; SDK_VERSION="$version"; break ;;
    esac
  fi
done
[ -n "$DOTNET_BIN" ] || fail "The .NET 8 SDK was not found. Install it with 'brew install dotnet@8' (or set DOTNET_ROOT) and retry."
export DOTNET_ROOT="$(dirname "$DOTNET_BIN")"
export PATH="$DOTNET_ROOT:$PATH"
export DOTNET_CLI_HOME="${DOTNET_CLI_HOME:-$ROOT/.config/dotnet-home}"
export DOTNET_NOLOGO=true DOTNET_CLI_TELEMETRY_OPTOUT=1
mkdir -p "$DOTNET_CLI_HOME"
case "$SDK_VERSION" in
  8.*) ;;
  *) fail "The .NET 8 SDK is required; found '${SDK_VERSION:-none}'." ;;
esac
case "$DOTNET_ROOT" in
  /tmp/*) warn "Using a temporary SDK at $DOTNET_ROOT. Install the .NET 8 SDK permanently (brew install dotnet@8) to avoid depending on /tmp." ;;
esac

# 2. Protected local configuration. Generated once, owner read/write only.
if [ ! -f "$CONFIG" ]; then
  umask 077
  SECRET="$(python3 -c 'import secrets;print(secrets.token_hex(32))' 2>/dev/null || openssl rand -hex 32)"
  cat > "$CONFIG" <<EOF
# Protected local development configuration for the macOS launcher. Never commit this file.
ConnectionStrings__Default="Host=localhost;Port=5432;Database=attendance_dev;Username=$(id -un)"
Jwt__Key="$SECRET"
ATTENDANCE_PORT=5000
Security__DeviceCredentialKeyPath="$ROOT/.config/device-credentials.key"
EOF
  chmod 600 "$CONFIG"
  echo "Created protected configuration at $CONFIG. An administrator account and licence still need to be provisioned once before login works."
fi
chmod 600 "$CONFIG" 2>/dev/null || true
[ "$(stat -f %Lp "$CONFIG" 2>/dev/null || echo 600)" = "600" ] || fail "The launcher configuration must be mode 600: $CONFIG"
# shellcheck disable=SC1090
set -a; . "$CONFIG"; set +a
[ -n "${ConnectionStrings__Default:-}" ] || fail "ConnectionStrings__Default is missing from $CONFIG."
[ -n "${Jwt__Key:-}" ] || fail "Jwt__Key is missing from $CONFIG."
[ "${#Jwt__Key}" -ge 32 ] || fail "Jwt__Key must be at least 32 characters."
PORT="${ATTENDANCE_PORT:-5000}"
export AttendanceSnapshotStorage__Path="${AttendanceSnapshotStorage__Path:-$ROOT/src/AttendanceSystem.Api/attendance_snapshots}"
export ASPNETCORE_ENVIRONMENT="${ASPNETCORE_ENVIRONMENT:-Development}"

# 3. PostgreSQL readiness and database existence check (libpq arguments derived from the Npgsql string).
CS="$ConnectionStrings__Default"
PG_HOST="$(printf '%s' "$CS" | sed -n 's/.*[Hh]ost=\([^;]*\).*/\1/p')"
PG_PORT="$(printf '%s' "$CS" | sed -n 's/.*[Pp]ort=\([^;]*\).*/\1/p')"
PG_DB="$(printf '%s' "$CS" | sed -n 's/.*[Dd]atabase=\([^;]*\).*/\1/p')"
PG_USER="$(printf '%s' "$CS" | sed -n 's/.*[Uu]sername=\([^;]*\).*/\1/p')"
PG_HOST="${PG_HOST:-localhost}"; PG_PORT="${PG_PORT:-5432}"; PG_USER="${PG_USER:-$(id -un)}"
export PGHOST="$PG_HOST" PGPORT="$PG_PORT" PGUSER="$PG_USER"
if ! pg_isready -q; then
  LOCK_HINT=""
  for pgdata in /opt/homebrew/var/postgresql@16 /usr/local/var/postgresql@16; do
    if [ -f "$pgdata/postmaster.pid" ]; then
      LOCK_HINT=" A postmaster.pid exists at $pgdata. An interrupted shutdown can leave it stale; confirm that no PostgreSQL process is using it before removing it manually."
      break
    fi
  done
  fail "PostgreSQL connection failed at $PG_HOST:$PG_PORT. Start PostgreSQL manually (for example: brew services start postgresql@16) and retry.$LOCK_HINT This launcher does not change Homebrew services, initialize databases or delete PostgreSQL lock files."
fi
if [ -n "$PG_DB" ] && [ "$(psql -d postgres -tAc "select 1 from pg_database where datname='$PG_DB'" 2>/dev/null | tr -d '[:space:]')" != "1" ]; then
  fail "Database $PG_DB does not exist. Create it manually (createdb $PG_DB) and retry. AAA Attendance does not initialize databases automatically."
fi

# 4. Database migrations before either service starts.
echo "Applying database migrations…"
if ! "$DOTNET_BIN" run --project tools/AttendanceSystem.Setup --no-launch-profile -- migrate >"$LOG_DIR/migrate.log" 2>&1; then
  tail -n 25 "$LOG_DIR/migrate.log" || true
  fail "Database migration failed; the schema was not advanced. See $LOG_DIR/migrate.log. The launcher does not reset the database."
fi

# 5. SPA assets.
if [ ! -f frontend/dist/index.html ]; then
  command -v npm >/dev/null 2>&1 || fail "Frontend build is missing and npm is not installed."
  echo "Building the frontend…"
  (cd frontend && npm ci >/dev/null 2>&1 || npm install >/dev/null 2>&1; npm run build >"$LOG_DIR/frontend.log" 2>&1) || fail "Frontend compilation failed. See $LOG_DIR/frontend.log"
fi

# 6. Release build so the launcher starts the real processes (clean SIGTERM handling).
echo "Building API and Worker…"
"$DOTNET_BIN" build src/AttendanceSystem.Api -c Release -v q --nologo >"$LOG_DIR/build-api.log" 2>&1 || { tail -n 20 "$LOG_DIR/build-api.log"; fail "Backend compilation failed while building the API. See $LOG_DIR/build-api.log"; }
"$DOTNET_BIN" build src/AttendanceSystem.Worker -c Release -v q --nologo >"$LOG_DIR/build-worker.log" 2>&1 || { tail -n 20 "$LOG_DIR/build-worker.log"; fail "Backend compilation failed while building the Worker. See $LOG_DIR/build-worker.log"; }
API_DLL="$ROOT/src/AttendanceSystem.Api/bin/Release/net8.0/AttendanceSystem.Api.dll"
WORKER_DLL="$ROOT/src/AttendanceSystem.Worker/bin/Release/net8.0/AttendanceSystem.Worker.dll"

# 7. Port-conflict handling: reuse a healthy instance, otherwise pick the next free port.
port_in_use() { lsof -nP -iTCP:"$1" -sTCP:LISTEN >/dev/null 2>&1; }
URL="http://127.0.0.1:$PORT"
if port_in_use "$PORT"; then
  if curl -fsS "$URL/health" >/dev/null 2>&1; then
    echo "Attendance System is already running at $URL"
    open "$URL" 2>/dev/null || true
    exit 0
  fi
  START_PORT="$((PORT + 1))"
  for candidate in $(seq "$START_PORT" "$((START_PORT + 8))"); do
    if ! port_in_use "$candidate"; then PORT="$candidate"; break; fi
  done
  URL="http://127.0.0.1:$PORT"
  if port_in_use "$PORT"; then fail "Ports ${ATTENDANCE_PORT:-5000}-$((START_PORT + 8)) are all in use."; fi
  echo "Port ${ATTENDANCE_PORT:-5000} was busy; using $PORT instead."
fi
export ASPNETCORE_URLS="$URL"

start_api() {
  (cd "$ROOT/src/AttendanceSystem.Api" && exec "$DOTNET_BIN" "$API_DLL" >>"$LOG_DIR/api.log" 2>&1) &
  API_PID=$!
}
start_worker() {
  (cd "$ROOT/src/AttendanceSystem.Worker" && exec "$DOTNET_BIN" "$WORKER_DLL" >>"$LOG_DIR/worker.log" 2>&1) &
  WORKER_PID=$!
}

# 8. API and Worker startup with a bounded health check.
echo "Starting API and Worker…"
start_api
start_worker
HEALTHY=0
for _ in $(seq 1 60); do
  if curl -fsS "$URL/health" >/dev/null 2>&1; then HEALTHY=1; break; fi
  sleep 1
done
if [ "$HEALTHY" != 1 ]; then
  echo "Last API log lines:"; tail -n 25 "$LOG_DIR/api.log" || true
  cleanup_processes
  fail "API startup failed: the API did not become healthy at $URL/health within 60 seconds. See $LOG_DIR/api.log. The Worker and API were stopped; PostgreSQL was not modified."
fi

# 8b. Worker startup failure is distinct from API readiness.
sleep 1
if ! kill -0 "$WORKER_PID" 2>/dev/null; then
  echo "Last Worker log lines:"; tail -n 25 "$LOG_DIR/worker.log" || true
  cleanup_processes
  fail "Worker startup failed: the Worker process exited while starting. See $LOG_DIR/worker.log. The API was stopped; PostgreSQL was not modified."
fi

# 9. Browser launch.
echo "AAA Attendance Management System is running at $URL"
open "$URL" 2>/dev/null || true
echo "Logs: $LOG_DIR/api.log and $LOG_DIR/worker.log"
echo "Press Ctrl+C to stop. A crashed API or Worker is restarted automatically."

# 10. Supervise and restart; graceful shutdown on Ctrl+C.
while [ "$STOPPING" = 0 ]; do
  sleep 2
  if ! kill -0 "$API_PID" 2>/dev/null; then
    echo "API exited unexpectedly; restarting…"
    start_api
    for _ in $(seq 1 30); do curl -fsS "$URL/health" >/dev/null 2>&1 && break; sleep 1; done
  fi
  if ! kill -0 "$WORKER_PID" 2>/dev/null; then
    echo "Worker exited unexpectedly; restarting…"
    start_worker
  fi
done
