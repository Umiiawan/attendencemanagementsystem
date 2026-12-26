#!/bin/bash
set -euo pipefail
umask 077
export H123_LEGACY_ISOLATED=1
work=/tmp/h123
api_dll=/opt/backend/api/AttendanceSystem.Api.dll
# Restart only the PID recorded by this container and the exact API command.
stop_api(){
  if [ -s "$work/api.pid" ]; then
    local p; p="$(cat "$work/api.pid")"
    [[ "$p" =~ ^[0-9]+$ ]] || exit 2
    if kill -0 "$p" 2>/dev/null; then
      tr '\0' '\n' <"/proc/$p/cmdline" | grep -Fx "$api_dll" >/dev/null || exit 2
      kill "$p"
      for i in $(seq 1 100); do [ ! -d "/proc/$p" ] && break; sleep .1; done
      if [ -r "/proc/$p/stat" ]; then [ "$(awk '{print $3}' "/proc/$p/stat")" = Z ] || exit 2; fi
    fi
    rm -f "$work/api.pid"
  fi
}
start_api(){
  (cd "$work/app"; exec dotnet "$api_dll" --contentRoot "$work/app") >>/evidence/api.log 2>&1 &
  echo "$!" >"$work/api.pid"
}
if [ "${1:-}" = restart-api ]; then
  [ -f /.dockerenv ] && [ -f "$work/isolation-ok" ] || exit 2
  stop_api
  start_api
  exit 0
fi
suite="${1:?suite required}"
case "$suite" in preflight|sprint-a|sprint-c|sprint-d|phase6|h074-regression|h074-worker-attendance|h09-discovery|h09-auth|h09-fingerprinting|h09-incomplete|h09-verified|h094-dahua);; *) exit 2;; esac
[ -f /.dockerenv ] && [ "$(id -u)" = 0 ] || exit 2
# Validate actual links, addresses and all routing tables before creating fixtures.
python3 /opt/legacy/network_guard.py initial >/evidence/network-initial.log 2>&1 || { cat /evidence/network-initial.log >&2; exit 2; }
mkdir -p "$work/app/wwwroot" "$work/storage" /evidence/screenshots
ip link add h123fixture type veth peer name h123empty
ip addr add 192.168.250.10/24 dev h123fixture
ip link set h123fixture up
ip link set h123empty up
phase=fixture
case "$suite" in h09-auth|h09-fingerprinting|h09-verified|h094-dahua)
  ip addr add 192.168.250.11/24 dev h123empty
  phase=candidate;;
esac
python3 /opt/legacy/network_guard.py "$phase" >/evidence/network-fixture.log 2>&1 || { cat /evidence/network-fixture.log >&2; exit 2; }
ip -br addr > /evidence/isolation.log
touch "$work/isolation-ok"
if [ "$suite" = preflight ]; then
  [ "$(dotnet --version)" = 8.0.134 ] || exit 2
  node -e 'const fs=require("node:fs");const {chromium}=require("/opt/legacy/frontend/node_modules/playwright-core");if(!fs.existsSync(chromium.executablePath())) process.exit(2)'
  echo 'PASS isolated namespace, fixture interfaces, pinned SDK and Chromium executable' >>/evidence/isolation.log
  exit 0
fi
export E2E_BASE=http://127.0.0.1:5097 E2E_API=http://127.0.0.1:5097
export E2E_ADMIN_USER=e2e-admin E2E_ADMIN_PASSWORD="Legacy-$(openssl rand -hex 16)!Aa1"
export H123_OWNER="$(openssl rand -hex 24)"
export PGHOST=127.0.0.1 PGPORT=5432 PGUSER=postgres PGPASSWORD="$(openssl rand -hex 24)"
export E2E_DB="h123_$(openssl rand -hex 8)" E2E_TEST_PHOTO="$work/synthetic.png" E2E_READY_FILE="$work/browser-ready"
export E2E_DB_NAME="$E2E_DB"
pgbin="$(find /usr/lib/postgresql -name initdb -type f | head -1 | xargs dirname)"
install -d -o postgres -g postgres "$work/pgdata"
# postgres can traverse only the temporary namespace directory, not credential/storage subdirs.
chmod 711 "$work"; printf '%s\n' "$PGPASSWORD" > "$work/pgpass"; chown postgres:postgres "$work/pgpass"
runuser -u postgres -- "$pgbin/initdb" -D "$work/pgdata" --auth-local=trust --auth-host=scram-sha-256 --pwfile="$work/pgpass" >/evidence/postgres-init.log 2>&1
rm "$work/pgpass"
runuser -u postgres -- "$pgbin/pg_ctl" -D "$work/pgdata" -l "$work/pgdata/server.log" -o "-h 127.0.0.1 -p 5432 -k $work/pgdata" -w start >>/evidence/postgres-init.log 2>&1
[ "$(psql -X -w -d postgres -Atc "SELECT count(*) FROM pg_database WHERE datname='attendance_dev'")" = 0 ] || exit 2
createdb "$E2E_DB"
[ "$(psql -X -w -d "$E2E_DB" -Atc 'SELECT current_database()')" = "$E2E_DB" ] || exit 2
printf 'Disposable DB confirmed; no attendance_dev; no default routes.\n' >>/evidence/isolation.log
printf '%s\n' "$H123_OWNER" | htpasswd -niBC 11 synthetic | sed 's/^synthetic://' >"$work/storage/owner-hash"
export ConnectionStrings__Default="Host=127.0.0.1;Port=5432;Database=$E2E_DB;Username=postgres;Password=$PGPASSWORD"
export Jwt__Issuer=H123Legacy Jwt__Audience=H123Legacy Jwt__Key="$(openssl rand -hex 32)" Jwt__ExpiryMinutes=480
export License__HardwareId="$(openssl rand -hex 32)" License__ProductName="Attendance System" License__OwnerCredentialHashPath="$work/storage/owner-hash" License__AllowRemoteSignup=false
export Security__DeviceCredentialKeyPath="$work/storage/device-key" EmployeePhotoStorage__Path="$work/storage/photos" AttendanceSnapshotStorage__Path="$work/storage/snapshots"
export ASPNETCORE_ENVIRONMENT=Testing DOTNET_ENVIRONMENT=Testing ASPNETCORE_URLS="$E2E_API"
export DOTNET_CLI_TELEMETRY_OPTOUT=1
cp -R /opt/legacy/frontend/dist/. "$work/app/wwwroot/"
printf '%s\n' '{"Serilog":{"MinimumLevel":"Information","WriteTo":[{"Name":"Console"}]}}' >"$work/app/appsettings.json"
cd "$work/app"
dotnet /opt/backend/setup/AttendanceSystem.Setup.dll migrate >/evidence/migrate.log 2>&1
psql -X -w -d "$E2E_DB" -v ON_ERROR_STOP=1 -c "INSERT INTO app_discovery_settings (id,auto_discovery_enabled,scan_on_startup,scan_on_network_changes,periodic_discovery_enabled,periodic_interval_seconds,authorized_interface_ids,updated_at,last_scan_state,last_scan_result_count) VALUES (1,false,false,false,false,60,'[]',now(),'Idle',0) ON CONFLICT (id) DO UPDATE SET auto_discovery_enabled=false,scan_on_startup=false,scan_on_network_changes=false,periodic_discovery_enabled=false,authorized_interface_ids='[]';" >/evidence/discovery-guard.log
if [ "$suite" = sprint-d ]; then
  dotnet /opt/backend/vendor/AttendanceSystem.VendorTool.dll gen-keys --private "$work/private.pem" --public "$work/public.pem" >/evidence/keys.log 2>&1
  export License__PublicKeyPem="$(cat "$work/public.pem")"
  dotnet /opt/backend/vendor/AttendanceSystem.VendorTool.dll create --hwid "$License__HardwareId" --customer "Synthetic Legacy" --email "legacy@example.test" --private "$work/private.pem" --out "$work/fixture.lic" >/evidence/license-fixture.log 2>&1
fi
start_api
for i in $(seq 1 60); do if curl --noproxy '*' -fsS "$E2E_API/health" >/dev/null 2>&1; then break; fi; sleep 1; done
curl --noproxy '*' -fsS "$E2E_API/health" >/dev/null
python3 /opt/legacy/seed.py "$suite" >/evidence/seed.log 2>&1
mkdir -p /opt/legacy/docs
ln -s /evidence/screenshots /opt/legacy/docs/screenshots
cd /opt/legacy/frontend
if [ "$suite" = h074-worker-attendance ]; then
  python3 /opt/legacy/fixture_zkteco_server.py --host 127.0.0.1 --port 14370 --employee-code FIX001 --punch-minutes-ago 0 >/evidence/device-fixture.log 2>&1 &
  node "e2e/$suite.mjs" >/evidence/browser.log 2>&1 &
  browser_pid=$!
  for i in $(seq 1 90); do [ -f "$E2E_READY_FILE" ] && break; kill -0 "$browser_pid" 2>/dev/null || break; sleep 1; done
  [ -f "$E2E_READY_FILE" ] || exit 1
  (cd "$work/app"; exec dotnet /opt/backend/worker/AttendanceSystem.Worker.dll) >/evidence/worker.log 2>&1 &
  wait "$browser_pid"
  # Preserve the original duplicate sync and processed outbox assertions.
  sleep 25
  emp="$(head -1 "$work/worker-ids")"; dev="$(tail -1 "$work/worker-ids")"
  [[ "$emp" =~ ^[a-f0-9-]{36}$ && "$dev" =~ ^[a-f0-9-]{36}$ ]] || exit 2
  [ "$(psql -X -w -d "$E2E_DB" -Atc "SELECT count(*) FROM attendance_logs WHERE employee_id='$emp' AND device_id='$dev'")" = 1 ]
  [ "$(psql -X -w -d "$E2E_DB" -Atc "SELECT count(*) FROM event_outbox WHERE event_type='AttendancePunchReceived' AND status='processed'")" -ge 1 ]
  [ "$(psql -X -w -d "$E2E_DB" -Atc "SELECT status FROM devices WHERE id='$dev'")" = online ]
  echo 'PASS worker dedupe, outbox and device status' >>/evidence/browser.log
else
  node "e2e/$suite.mjs" >/evidence/browser.log 2>&1
fi
# Some older scripts report failure without returning a nonzero process status.
if grep -Eq '^[[:space:]]*FAIL([[:space:]]|:)' /evidence/browser.log; then exit 1; fi
grep -Eq '^[[:space:]]*PASS([[:space:]]|:)' /evidence/browser.log || exit 1
# Do not silently treat omitted cases as accepted.
if grep -Eq '^[[:space:]]*(SKIP|BLOCKED)([[:space:]]|:)' /evidence/browser.log; then exit 3; fi
echo 'Suite process and assertions completed' >/evidence/suite-complete
