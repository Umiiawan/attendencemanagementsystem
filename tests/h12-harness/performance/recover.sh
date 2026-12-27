#!/bin/bash
# H12.5A: reuse the exact prior image and verified successful measurements.
set -euo pipefail
umask 077
unset PYTHONOPTIMIZE
cd "$(dirname "$0")/../../.."
root="$PWD"; harness="$root/tests/h12-harness/performance"; patch="$root/.config/h125a"
checkpoint=542c1aaa5fb411d0ac2869dd35feef8eda399957
oldkey=a6f01bfbea52b7a602511e4c2ef4a2f8320e483548a18235bab2d2b172da8678
[ "$(git branch --show-current)" = feature/smart-device-discovery ] && [ "$(git rev-parse HEAD)" = "$checkpoint" ] || { echo 'STOP: checkpoint changed'; exit 2; }
python3 - "$checkpoint" <<'PY'
from pathlib import Path
import subprocess,sys
base=sys.argv[1]; dto='src/AttendanceSystem.Application/DTOs/Devices/DeviceManagement.cs'; writer='src/AttendanceSystem.Api/Reporting/ReportFileWriter.cs'
changed=subprocess.check_output(['git','diff','--name-only','-z',base,'--','src','tools','global.json']).decode().split('\0')[:-1]
assert set(changed)=={dto,writer}, 'Unexpected backend change'
s=subprocess.check_output(['git','show',base+':'+dto]).decode(); old='[property: Range(1, 3600)] int IntervalSeconds'; assert s.count(old)==1
assert Path(dto).read_text()==s.replace(old,'[param: Range(1, 3600)] int IntervalSeconds')
PY
python3 "$harness/recovery_evidence.py" verify
export PATH=/opt/homebrew/bin:/usr/local/bin:/usr/bin:/bin:/usr/sbin:/sbin
unset DOCKER_HOST DOCKER_CONTEXT DOCKER_TLS_VERIFY DOCKER_CERT_PATH
ctx=$(docker context show); endpoint=$(docker context inspect "$ctx" --format '{{.Endpoints.docker.Host}}')
[[ "$endpoint" == unix:///* ]] || { echo 'STOP: remote Docker refused'; exit 2; }
d=(docker --context "$ctx")
logroot="$root/.config/logs/h12/h125a-local"; mkdir -p "$logroot"
"${d[@]}" info --format '{{.ServerVersion}}' >"$logroot/docker-preflight.log" 2>&1 || { echo 'Local Docker socket unavailable; no runtime attempted.'; exit 2; }
old="h125-benchmark:${oldkey:0:24}"
[ "$("${d[@]}" image inspect --format '{{index .Config.Labels "h125.key"}}' "$old")" = "$oldkey" ] || { echo 'STOP: original benchmark image not found'; exit 2; }
oldid=$("${d[@]}" image inspect --format '{{.Id}}' "$old")
# Docker classic/config and containerd/manifest IDs differ; all three exact IDs came from original build evidence.
case "$oldid" in sha256:5a990b887b08ff303d866b1e8cdab97ef54100ea3c0d46cee643cd4a3587877b|sha256:a890d644378f21c9a2a0ea197a561a450455225136faaa2f4aef3443f5eb5899|sha256:4890882d61c111e9e3c3a1be06969fb4dcf7c1d63c8bf5af2317332b0e2b1951);; *) echo 'STOP: original image ID differs from recorded build'; exit 2;; esac
[ "$("${d[@]}" image inspect --format '{{.Os}}/{{.Architecture}}' "$oldid")" = linux/arm64 ] || exit 2
key=$(python3 - "$oldid" <<'PY'
import pathlib,hashlib,sys
h=hashlib.sha256(sys.argv[1].encode()); p=pathlib.Path('tests/h12-harness/performance')
for f in [p/x for x in ('recover.sh','recovery-runtime.sh','stability.cjs','benchmark.py','recovery_evidence.py')]+[pathlib.Path('.config/h125a/evidence.json'),pathlib.Path('.config/h125a/patch/AttendanceSystem.Application.dll')]:
 h.update(str(f).encode()+b'\0'); h.update(hashlib.sha256(f.read_bytes()).digest())
print(h.hexdigest())
PY
)
run="$logroot/$key"; mkdir -p "$run"; chmod 700 "$run"
echo "Protected recovery evidence: ${run#$root/}"
lock="$run/running.lock"; mkdir "$lock" || { echo 'STOP: active/stale recovery lock; inspect before removing'; exit 2; }
cid=''; owner=''
cleanup(){
 if [ -n "$cid" ] && [ "$("${d[@]}" inspect --format '{{index .Config.Labels "h125a.owner"}}' "$cid" 2>/dev/null || true)" = "$owner" ]; then "${d[@]}" rm -f "$cid" >>"$run/cleanup.log" 2>&1 || true; fi
 cid=''
}
trap 'cleanup; rmdir "$lock"' EXIT; trap 'exit 130' INT; trap 'exit 143' TERM
image="h125a-recovery:${key:0:24}"
if [ "$("${d[@]}" image inspect --format '{{index .Config.Labels "h125a.key"}}' "$image" 2>/dev/null || true)" != "$key" ]; then
 stage=$(mktemp -d "$run/overlay.XXXXXXXX")
 cp "$patch/patch/AttendanceSystem.Application.dll" "$stage/"
 cp "$harness"/{benchmark.py,stability.cjs,recovery-runtime.sh} "$stage/"
 cat > "$stage/Dockerfile" <<'DOCKER'
ARG BASE_IMAGE
FROM ${BASE_IMAGE}
COPY AttendanceSystem.Application.dll /opt/h125/backend/api/AttendanceSystem.Application.dll
COPY AttendanceSystem.Application.dll /opt/h125/backend/worker/AttendanceSystem.Application.dll
COPY AttendanceSystem.Application.dll /opt/h125/backend/setup/AttendanceSystem.Application.dll
COPY benchmark.py stability.cjs recovery-runtime.sh /opt/h125/
DOCKER
 "${d[@]}" build --network none --pull=false --platform linux/arm64 --build-arg "BASE_IMAGE=$old" --label "h125a.key=$key" --label "h125a.base=$oldid" --tag "$image" "$stage" >"$stage/build.log" 2>&1 || { echo 'Recovery overlay build failed'; exit 2; }
fi
[ "$("${d[@]}" image inspect --format '{{index .Config.Labels "h125a.key"}}' "$image")" = "$key" ]
[ "$("${d[@]}" image inspect --format '{{index .Config.Labels "h125a.base"}}' "$image")" = "$oldid" ]
imageid=$("${d[@]}" image inspect --format '{{.Id}}' "$image")
[ "$("${d[@]}" image inspect --format '{{.Os}}/{{.Architecture}}' "$imageid")" = linux/arm64 ]
failed=0
for n in 100 500 1000; do
 completed=$(python3 "$harness/recovery_evidence.py" status "$run" "$n" "$imageid")
 if [ "$completed" = 4 ]; then echo "$n: all stages already verified; skipped"; continue; fi
 out=$(mktemp -d "$run/$n.XXXXXXXX"); owner=$(openssl rand -hex 12)
 python3 "$harness/recovery_evidence.py" prepare "$run" "$n" "$imageid" "$out"
 cid=$("${d[@]}" create --init --name "h125a-$owner" --label "h125a.owner=$owner" --network none --memory 4g --cpus 2 --pids-limit 512 --shm-size 512m --security-opt no-new-privileges --mount "type=bind,source=$out,target=/evidence" --entrypoint /usr/bin/timeout "$imageid" --signal=TERM --kill-after=10s 25m /bin/bash /opt/h125/recovery-runtime.sh "$n" 2>"$out/create.stderr") || { failed=1; cid=''; continue; }
 [[ "$cid" =~ ^[a-f0-9]{64}$ ]] || exit 2
 [ "$("${d[@]}" inspect --format '{{.HostConfig.NetworkMode}}/{{.HostConfig.Privileged}}' "$cid")" = none/false ] || exit 2
 echo "$n: resuming $((4-completed)) unfinished stability stages; HTTP and DB recovery preserved"
 rc=0; "${d[@]}" start -a "$cid" >"$out/container.log" 2>&1 || rc=$?
 "${d[@]}" inspect --format '{{json .State}}' "$cid" >"$out/container-state.json"
 cleanup
 if ! python3 "$harness/recovery_evidence.py" record "$run" "$n" "$imageid" "$out"; then failed=1; continue; fi
 completed=$(python3 "$harness/recovery_evidence.py" status "$run" "$n" "$imageid")
 if [ "$rc" = 0 ] && [ "$completed" = 4 ]; then echo "$n: configured probes completed across verified runs"; else echo "$n: PARTIAL; inspect ${out#$root/}"; failed=1; fi
done
exit "$failed"
