#!/bin/bash
# Local-only destructive DR rehearsal in a disposable network-none container.
set -euo pipefail
umask 077
export PYTHONDONTWRITEBYTECODE=1
unset PYTHONOPTIMIZE DOCKER_HOST DOCKER_CONTEXT DOCKER_TLS_VERIFY DOCKER_CERT_PATH
cd "$(dirname "$0")/../../.."
root=$PWD; harness="$root/tests/h12-harness/backup"
[ "$(git branch --show-current)" = feature/smart-device-discovery ] || exit 2
[ "$(git rev-parse HEAD)" = 542c1aaa5fb411d0ac2869dd35feef8eda399957 ] || exit 2
export PATH=/opt/homebrew/bin:/usr/local/bin:/usr/bin:/bin:/usr/sbin:/sbin
base=sha256:82ddf1974666699dbd60fdf2224aa0a8926af45325833914d60c1dcf964044da
logroot="$root/.config/logs/h12/h126-local"; mkdir -p "$logroot"; chmod 700 "$logroot"
historical=$(python3 "$harness/resume.py" "$logroot")
ctx=$(docker context show); endpoint=$(docker context inspect "$ctx" --format '{{.Endpoints.docker.Host}}')
[[ "$endpoint" == unix:///* ]] || { echo 'STOP: remote Docker refused'; exit 2; }
d=(docker --context "$ctx")
preflight=$(mktemp "$logroot/preflight.XXXXXXXX")
"${d[@]}" info --format '{{.ServerVersion}}' >"$preflight" 2>&1 || { echo 'Local Docker unavailable; no runtime attempted.'; exit 2; }
key=$(python3 - "$base" <<'PY'
import hashlib,pathlib,sys,subprocess
h=hashlib.sha256(sys.argv[1].encode())
paths=set(subprocess.check_output(['git','ls-files','-z','--','src','tools','global.json']).decode().split('\0'))
paths.update(subprocess.check_output(['git','ls-files','--others','--exclude-standard','-z','--','src','tools']).decode().split('\0'))
paths.update(str(p) for p in pathlib.Path('tests/h12-harness/backup').glob('*') if p.is_file())
for name in sorted(paths):
 p=pathlib.Path(name)
 if name and p.is_file() and p.suffix in ('.cs','.csproj','.png','.json','.sh','.py','.psql'):
  # Configuration never enters the context/fingerprint; only compilation sources and harness.
  if p.suffix=='.json' and name!='global.json': continue
  h.update(name.encode()+b'\0'+hashlib.sha256(p.read_bytes()).digest())
print(h.hexdigest())
PY
)
run="$logroot/$key"; mkdir -p "$run"; chmod 700 "$run"
echo "Protected DR evidence: ${run#$root/}"
# A completed receipt is reusable only when all exact result bytes still match.
if [ -f "$run/accepted.json" ]; then
 python3 "$harness/receipt.py" verify "$run"; echo 'Accepted exact-source DR rehearsal preserved.'; exit 0
fi
lock="$run/running.lock"; mkdir "$lock" || { echo 'STOP: active/stale lock; inspect before removal'; exit 2; }
cid=''; owner=''
cleanup(){
 if [ -n "$cid" ] && [ "$("${d[@]}" inspect --format '{{index .Config.Labels "h126.owner"}}' "$cid" 2>/dev/null || true)" = "$owner" ]; then "${d[@]}" rm -f "$cid" >>"$run/cleanup.log" 2>&1 || true; fi
 rmdir "$lock" 2>/dev/null || true
}
trap cleanup EXIT
trap 'exit 130' INT TERM
out=$(mktemp -d "$run/attempt.XXXXXXXX")
printf '%s\n' "$historical" >"$out/prior-stages.json"
# Exact-source cached image or offline overlay from a verified local ancestor.
imageid=$(python3 "$harness/images.py" "$ctx" "$key" "$run")
python3 "$harness/checkpoint.py" prepare "$run" "$out" "$imageid"
owner=$(openssl rand -hex 12)
cid=$("${d[@]}" create --init --name "h126-$owner" --label "h126.owner=$owner" --network none --memory 4g --cpus 2 --pids-limit 512 --security-opt no-new-privileges --mount "type=bind,source=$out,target=/evidence" --entrypoint /usr/bin/timeout "$imageid" --signal=TERM --kill-after=15s 12m /bin/bash /opt/h126/runtime.sh)
[[ "$cid" =~ ^[a-f0-9]{64}$ ]] || exit 2
[ "$("${d[@]}" inspect --format '{{.HostConfig.NetworkMode}}/{{.HostConfig.Privileged}}' "$cid")" = none/false ] || exit 2
rc=0; "${d[@]}" start -a "$cid" >"$out/container.log" 2>&1 || rc=$?
"${d[@]}" inspect --format '{{json .State}}' "$cid" >"$out/container-state.json"
printf '%s\n' "$imageid" >"$out/image-id"
if [ "$rc" != 0 ]; then
 python3 "$harness/checkpoint.py" record "$run" "$out" "$imageid"
 echo "DR PARTIAL: inspect ${out#$root/}"; exit 1
fi
python3 "$harness/receipt.py" record "$run" "$out"
echo 'Configured isolated DR probes accepted; inspect protected aggregate measurements.'
