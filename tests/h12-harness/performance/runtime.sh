#!/bin/bash
set -euo pipefail
umask 077
n=${1:?employee count required}; case "$n" in 100|500|1000);; *) exit 2;; esac
[ -f /.dockerenv ] && [ "$(id -u)" = 0 ] || exit 2
python3 /opt/h125/network_guard.py initial >/evidence/network.log 2>&1
work=/tmp/h125; [ ! -e "$work" ] || exit 2
mkdir -p "$work/app/wwwroot" "$work/storage"; chmod 711 "$work"
export E2E_API=http://127.0.0.1:5097 E2E_DB="h125_$(openssl rand -hex 8)"
export H125_PASSWORD="Perf-$(openssl rand -hex 16)!Aa1" H125_OWNER="$(openssl rand -hex 24)"
export PGHOST=127.0.0.1 PGPORT=5432 PGUSER=postgres PGPASSWORD="$(openssl rand -hex 24)"
pgbin="$(find /usr/lib/postgresql -name initdb -type f | head -1 | xargs dirname)"
install -d -o postgres -g postgres "$work/pgdata"
printf '%s\n' "$PGPASSWORD" > "$work/pgpass"; chown postgres:postgres "$work/pgpass"
runuser -u postgres -- "$pgbin/initdb" -D "$work/pgdata" --auth-local=trust --auth-host=scram-sha-256 --pwfile="$work/pgpass" >/evidence/postgres.log 2>&1
rm "$work/pgpass"
start_db(){ runuser -u postgres -- "$pgbin/pg_ctl" -D "$work/pgdata" -l "$work/pgdata/server.log" -o "-h 127.0.0.1 -p 5432 -k $work/pgdata" -w start >>/evidence/postgres.log 2>&1; }
start_db
[ "$(psql -X -w -d postgres -Atc "SELECT count(*) FROM pg_database WHERE datname='attendance_dev'")" = 0 ] || exit 2
createdb "$E2E_DB"
[ "$(psql -X -w -d "$E2E_DB" -Atc 'SELECT current_database()')" = "$E2E_DB" ] || exit 2
printf '%s\n' "$H125_OWNER" | htpasswd -niBC 11 synthetic | sed 's/^synthetic://' >"$work/storage/owner-hash"
export ConnectionStrings__Default="Host=127.0.0.1;Port=5432;Database=$E2E_DB;Username=postgres;Password=$PGPASSWORD;Timeout=5;Command Timeout=60"
export Jwt__Issuer=H125Performance Jwt__Audience=H125Performance Jwt__Key="$(openssl rand -hex 32)" Jwt__ExpiryMinutes=480
export License__HardwareId="$(openssl rand -hex 32)" License__ProductName="Attendance System" License__OwnerCredentialHashPath="$work/storage/owner-hash" License__AllowRemoteSignup=false
export Security__DeviceCredentialKeyPath="$work/storage/device-key" EmployeePhotoStorage__Path="$work/storage/photos" AttendanceSnapshotStorage__Path="$work/storage/snapshots"
export ASPNETCORE_ENVIRONMENT=Testing DOTNET_ENVIRONMENT=Testing ASPNETCORE_URLS="$E2E_API" DOTNET_CLI_TELEMETRY_OPTOUT=1
export TZ=Asia/Karachi
cp -R /opt/h125/dist/. "$work/app/wwwroot/"
printf '%s\n' '{"Serilog":{"MinimumLevel":{"Default":"Warning","Override":{"Microsoft.EntityFrameworkCore.Database.Command":"Information"}},"WriteTo":[{"Name":"Console"}]}}' >"$work/app/appsettings.json"
cd "$work/app"
dotnet /opt/h125/backend/setup/AttendanceSystem.Setup.dll migrate >/evidence/migrate.log 2>&1
psql -X -w -d "$E2E_DB" -v ON_ERROR_STOP=1 -c "INSERT INTO app_discovery_settings (id,auto_discovery_enabled,scan_on_startup,scan_on_network_changes,periodic_discovery_enabled,periodic_interval_seconds,authorized_interface_ids,updated_at,last_scan_state,last_scan_result_count) VALUES (1,false,false,false,false,60,'[]',now(),'Idle',0) ON CONFLICT (id) DO UPDATE SET auto_discovery_enabled=false,scan_on_startup=false,scan_on_network_changes=false,periodic_discovery_enabled=false,authorized_interface_ids='[]';" >/evidence/discovery-disabled.log
psql -X -w -d "$E2E_DB" -v employee_count="$n" -f /opt/h125/seed.psql >/evidence/seed.log
[ "$(psql -X -w -d "$E2E_DB" -Atc 'SELECT count(*) FROM employees')" = "$n" ]
[ "$(psql -X -w -d "$E2E_DB" -Atc 'SELECT count(*) FROM attendance_summaries')" = "$((n*30))" ]
[ "$(psql -X -w -d "$E2E_DB" -Atc 'SELECT count(*) FROM attendance_logs')" = "$((n*48))" ]
psql -X -w -d "$E2E_DB" -f /opt/h125/plans.psql >/evidence/query-plans.log
printf 'fresh disposable DB; discovery off; synthetic row counts verified\n' > /evidence/isolation.log
touch "$work/isolation-ok"
(dotnet /opt/h125/backend/api/AttendanceSystem.Api.dll --contentRoot "$work/app") >/evidence/api.log 2>&1 & api_pid=$!
for i in $(seq 1 60); do if curl --noproxy '*' -fsS "$E2E_API/health" >/dev/null 2>&1; then break; fi; sleep 1; done
curl --noproxy '*' -fsS "$E2E_API/health" >/dev/null
# Scope is entire isolated container, including DB, API, report request/client and browser.
resource_sample(){ date +%s; for name in cpu.stat memory.current memory.peak memory.events; do if [ -r "/sys/fs/cgroup/$name" ]; then printf '\n%s\n' "$name"; cat "/sys/fs/cgroup/$name"; fi; done; ps -p "$api_pid" -o pid,pcpu,rss,etime || true; }
resource_sample > /evidence/resources-before.txt
rc=0; python3 /opt/h125/benchmark.py "$n" >/evidence/http.log 2>&1 || rc=$?
resource_sample > /evidence/resources-after-http.txt
# Stability probe uses only a loopback fixture, never real device endpoints.
stability_rc=0; node /opt/h125/stability.cjs "$n" >/evidence/stability.log 2>&1 || stability_rc=$?
# Stop and recover only the fresh in-container PostgreSQL cluster; API stays running.
recovery_rc=0
if [ -s "$work/auth.json" ]; then
  runuser -u postgres -- "$pgbin/pg_ctl" -D "$work/pgdata" -m fast -w stop >>/evidence/postgres.log 2>&1
  python3 /opt/h125/db_probe.py down "$n" >/evidence/db-down.log 2>&1 || recovery_rc=$?
  start_db
  python3 /opt/h125/db_probe.py up "$n" >/evidence/db-recovery.log 2>&1 || recovery_rc=$?
else recovery_rc=2; fi
resource_sample > /evidence/resources-after.txt
printf 'http_exit=%s\nstability_exit=%s\ndb_recovery_exit=%s\n' "$rc" "$stability_rc" "$recovery_rc" > /evidence/results-status.txt
[ "$rc" = 0 ] && [ "$stability_rc" = 0 ] && [ "$recovery_rc" = 0 ] || exit 1
kill -0 "$api_pid"
printf 'All configured probes completed\n' > /evidence/complete
