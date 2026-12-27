#!/bin/bash
# Only new H12.7A synthetic license and encrypted backup groups. Refuses remote Docker.
set -euo pipefail
umask 077
unset DOCKER_HOST DOCKER_CONTEXT DOCKER_TLS_VERIFY DOCKER_CERT_PATH PYTHONOPTIMIZE
cd "$(dirname "$0")/../../.."; root=$PWD
[ "$(git branch --show-current)" = feature/smart-device-discovery ] || exit 2
[ "$(git rev-parse HEAD)" = 542c1aaa5fb411d0ac2869dd35feef8eda399957 ] || exit 2
export PATH=/opt/homebrew/bin:/usr/local/bin:/usr/bin:/bin:/usr/sbin:/sbin
base=sha256:90a6fbc06ecd580e8dacc6fe51693669cfb5854c771f9311fe2d36319e134b76
basekey=2c3f5327f2d7007b7a2e6283ed814fac9f24e36f818a782667fb4b8173c26b44
key=$(python3 - <<'PY'
import hashlib,json,pathlib
p=pathlib.Path('.config/h127a/fingerprint.json')
m=json.loads(p.read_text())
assert all(hashlib.sha256(pathlib.Path(f).read_bytes()).hexdigest()==h for f,h in m.items()),'Reviewed source changed'
print(hashlib.sha256(p.read_bytes()).hexdigest())
PY
)
run="$root/.config/logs/h12/h127a-local/$key"; mkdir -p "$run"; chmod 700 "$run"
echo "Protected H12.7A evidence: ${run#$root/}"
verify_group(){
 python3 - "$run" "$1" <<'PY'
import hashlib,json,pathlib,sys
r=pathlib.Path(sys.argv[1])/sys.argv[2]; p=r/'accepted.json'
if not p.exists(): sys.exit(1)
m=json.loads(p.read_text())
for f,h in m['hashes'].items(): assert hashlib.sha256((r/m['attempt']/f).read_bytes()).hexdigest()==h
d=json.loads((r/m['attempt']/'results.json').read_text())
expected={'license':{'legacy-enrollment','owner-renewal-idempotent','database-tamper-rejected','machine-binding','database-rollback-rejected'},'backup':{'legacy-enrollment','encrypted-manual','encrypted-scheduled-preserves-history','encrypted-pair','wrong-missing-corrupt-rejected-before-mutation','interrupted-encrypted-restore','external-key-restore-and-encrypted-safety','restore-cannot-rollback-renewal','explicit-legacy-restore'}}
assert d['mode']==sys.argv[2] and set(d['stages'])==expected[sys.argv[2]] and all(v is True for v in d['stages'].values())
s=json.loads((r/m['attempt']/'state.json').read_text())
assert s['Status']=='exited' and s['ExitCode']==0 and not s['OOMKilled']
assert (r/m['attempt']/'isolation.log').read_text()=='network-none disposable cluster; no attendance_dev\n'
PY
}
pending=()
for group in license backup; do
 if [ -e "$run/$group/accepted.json" ]; then
   verify_group "$group" || { echo 'STOP: accepted receipt changed'; exit 2; }
   echo "Preserved accepted $group group"
 else pending+=("$group"); fi
done
[ "${#pending[@]}" -gt 0 ] || { echo 'All H12.7A changed-path groups accepted'; exit 0; }
lock="$run/running.lock"; mkdir "$lock" || { echo 'STOP: runner lock exists'; exit 2; }
cid=''; owner=''
cleanup(){
 if [ -n "$cid" ] && [ "$("${d[@]}" inspect --format '{{index .Config.Labels "h127a.owner"}}' "$cid" 2>/dev/null || true)" = "$owner" ]; then "${d[@]}" rm -f "$cid" >>"$run/cleanup.log" 2>&1 || true; fi
 rmdir "$lock" 2>/dev/null || true
}
trap cleanup EXIT
trap 'exit 130' INT TERM
ctx=$(docker context show); endpoint=$(docker context inspect "$ctx" --format '{{.Endpoints.docker.Host}}')
[[ "$endpoint" == unix:///* ]] || { echo 'STOP: remote Docker refused'; exit 2; }
d=(docker --context "$ctx")
"${d[@]}" info --format '{{.ServerVersion}}' >"$run/docker-preflight.log" 2>&1 || { echo 'Local Docker unavailable; no runtime attempted'; exit 2; }
[ "$("${d[@]}" image inspect --format '{{.Id}}/{{.Os}}/{{.Architecture}}/{{index .Config.Labels "h126.key"}}' "$base")" = "$base/linux/arm64/$basekey" ] || { echo 'STOP: verified DR image unavailable; restore the exact cached image'; exit 2; }
tag="h127a-protection:${key:0:24}"
if ! "${d[@]}" image inspect "$tag" >"$run/image-inspect.json" 2>/dev/null; then
 sdk=/opt/homebrew/opt/dotnet@8
 [ "$("$sdk/bin/dotnet" --version)" = 8.0.134 ] || exit 2
 export DOTNET_ROOT="$sdk/libexec" DOTNET_CLI_HOME="$root/.config/dotnet-home"
 build=$(mktemp -d "$run/build.XXXXXXXX"); mkdir "$build/context"
 for project in src/AttendanceSystem.Api/AttendanceSystem.Api.csproj src/AttendanceSystem.Worker/AttendanceSystem.Worker.csproj tools/AttendanceSystem.Setup/AttendanceSystem.Setup.csproj; do
  name=$(basename "$project" .csproj)
  "$sdk/bin/dotnet" build "$project" --no-restore -m:1 -p:UseSharedCompilation=false -v q >"$build/$name.log" 2>&1
  cp "$(dirname "$project")/bin/Debug/net8.0/$name.dll" "$build/context/"
 done
 for name in AttendanceSystem.Application AttendanceSystem.DAL AttendanceSystem.Infrastructure AttendanceSystem.Realtime; do
  cp "src/$name/bin/Debug/net8.0/$name.dll" "$build/context/"
 done
 cp tests/h12-harness/security/{runtime.sh,probe.py} tests/h12-harness/backup/interruptions.py "$build/context/"
 basetag="h126-dr:${basekey:0:24}"
 existing=$("${d[@]}" image inspect --format '{{.Id}}' "$basetag" 2>/dev/null || true)
 if [ -z "$existing" ]; then "${d[@]}" image tag "$base" "$basetag"; else [ "$existing" = "$base" ] || exit 2; fi
 cat >"$build/context/Dockerfile" <<DOCKER
FROM $basetag
COPY AttendanceSystem.Application.dll AttendanceSystem.DAL.dll AttendanceSystem.Infrastructure.dll AttendanceSystem.Realtime.dll /opt/h125/backend/api/
COPY AttendanceSystem.Application.dll AttendanceSystem.DAL.dll AttendanceSystem.Infrastructure.dll AttendanceSystem.Realtime.dll /opt/h125/backend/worker/
COPY AttendanceSystem.Application.dll AttendanceSystem.DAL.dll AttendanceSystem.Infrastructure.dll AttendanceSystem.Realtime.dll /opt/h125/backend/setup/
COPY AttendanceSystem.Api.dll /opt/h125/backend/api/
COPY AttendanceSystem.Worker.dll /opt/h125/backend/worker/
COPY AttendanceSystem.Setup.dll /opt/h125/backend/setup/
COPY runtime.sh probe.py interruptions.py /opt/h127a/
LABEL h127a.key="$key" h127a.parent="$base"
DOCKER
 "${d[@]}" build --network none --pull=false --platform linux/arm64 -t "$tag" "$build/context" >"$build/image.log" 2>&1
fi
[ "$("${d[@]}" image inspect --format '{{.Os}}/{{.Architecture}}/{{index .Config.Labels "h127a.key"}}/{{index .Config.Labels "h127a.parent"}}' "$tag")" = "linux/arm64/$key/$base" ] || exit 2
image=$("${d[@]}" image inspect --format '{{.Id}}' "$tag")
for group in "${pending[@]}"; do
 mkdir -p "$run/$group"; out=$(mktemp -d "$run/$group/attempt.XXXXXXXX")
 owner=$(openssl rand -hex 12)
 cid=$("${d[@]}" create --init --name "h127a-$owner" --label "h127a.owner=$owner" --network none --memory 4g --cpus 2 --pids-limit 512 --security-opt no-new-privileges --mount "type=bind,source=$out,target=/evidence" --entrypoint /usr/bin/timeout "$image" --signal=TERM --kill-after=15s 12m /bin/bash /opt/h127a/runtime.sh "$group")
 [ "$("${d[@]}" inspect --format '{{.HostConfig.NetworkMode}}/{{.HostConfig.Privileged}}' "$cid")" = none/false ] || exit 2
 rc=0; "${d[@]}" start -a "$cid" >"$out/container.log" 2>&1 || rc=$?
 "${d[@]}" inspect --format '{{json .State}}' "$cid" >"$out/state.json"
 printf '%s\n' "$image" >"$out/image-id"
 "${d[@]}" rm -f "$cid" >>"$run/cleanup.log" 2>&1; cid=''
 [ "$rc" = 0 ] || { echo "PARTIAL $group: ${out#$root/}"; exit 1; }
 python3 - "$out" "$group" <<'PY'
import hashlib,json,pathlib,sys
p=pathlib.Path(sys.argv[1]);d=json.loads((p/'results.json').read_text());s=json.loads((p/'state.json').read_text())
expected={'license':{'legacy-enrollment','owner-renewal-idempotent','database-tamper-rejected','machine-binding','database-rollback-rejected'},'backup':{'legacy-enrollment','encrypted-manual','encrypted-scheduled-preserves-history','encrypted-pair','wrong-missing-corrupt-rejected-before-mutation','interrupted-encrypted-restore','external-key-restore-and-encrypted-safety','restore-cannot-rollback-renewal','explicit-legacy-restore'}}
assert d['mode']==sys.argv[2] and set(d['stages'])==expected[sys.argv[2]] and all(v is True for v in d['stages'].values())
assert s['Status']=='exited' and s['ExitCode']==0 and not s['OOMKilled']
assert (p/'isolation.log').read_text()=='network-none disposable cluster; no attendance_dev\n'
m={'attempt':p.name,'hashes':{f.name:hashlib.sha256(f.read_bytes()).hexdigest() for f in p.iterdir() if f.is_file()}}
tmp=p.parent/'accepted.tmp';tmp.write_text(json.dumps(m,indent=2)+'\n');tmp.replace(p.parent/'accepted.json')
PY
 verify_group "$group"
 echo "Accepted $group group"
done
echo 'Configured H12.7A runtime groups accepted; see protected evidence.'
