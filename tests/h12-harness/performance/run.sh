#!/bin/bash
# H12.5 local-only runner. No live app/DB/device use. Never run a backend on the host.
set -euo pipefail
umask 077
cd "$(dirname "$0")/../../.."
root="$PWD"; harness="$root/tests/h12-harness/performance"
checkpoint=542c1aaa5fb411d0ac2869dd35feef8eda399957
[ "$(git branch --show-current)" = feature/smart-device-discovery ] && [ "$(git rev-parse HEAD)" = "$checkpoint" ] || { echo 'STOP: checkpoint branch or HEAD changed'; exit 2; }
# Benchmark the checkpoint plus the exact reviewed PDF candidate, not stray edits.
# The only authorized backend candidate is the measured immutable PDF image reuse.
python3 - "$checkpoint" <<'PYWRITER'
from pathlib import Path
import subprocess,sys
base=sys.argv[1]; path='src/AttendanceSystem.Api/Reporting/ReportFileWriter.cs'
changed=subprocess.check_output(['git','diff','--name-only','-z',base,'--','src','tools','global.json']).decode().split('\0')[:-1]
assert changed==[path], 'Unexpected backend change; reassess before benchmarking'
s=subprocess.check_output(['git','show',base+':'+path]).decode()
s=s.replace('        var headers = report.Columns;\n        var weights','        // A stable immutable image lets the PDF backend reuse the same resource on every page.\n        using var logoImage = SKImage.FromBitmap(logo) ?? throw new InvalidOperationException("AAA logo image is invalid.");\n        var headers = report.Columns;\n        var weights',1).replace('canvas.DrawBitmap(logo, SKRect.Create(margin, margin + 12, logo.Width * scale, logo.Height * scale));','canvas.DrawImage(logoImage, SKRect.Create(margin, margin + 12, logo.Width * scale, logo.Height * scale));')
assert Path(path).read_text()==s, 'PDF candidate differs from reviewed optimization'
PYWRITER
export PATH=/opt/homebrew/bin:/usr/local/bin:/usr/bin:/bin:/usr/sbin:/sbin
unset DOCKER_HOST DOCKER_CONTEXT DOCKER_TLS_VERIFY DOCKER_CERT_PATH
ctx=$(docker context show); endpoint=$(docker context inspect "$ctx" --format '{{.Endpoints.docker.Host}}')
[[ "$endpoint" == unix:///* ]] || { echo 'STOP: remote Docker refused'; exit 2; }
d=(docker --context "$ctx")
mkdir -p "$root/.config/logs/h12/h125-local"
logroot="$root/.config/logs/h12/h125-local"
"${d[@]}" info --format '{{.ServerVersion}}' >"$logroot/docker-preflight.log" 2>&1 || { echo 'Local Docker socket unavailable; no runtime attempted.'; exit 2; }
basekey=549e6f52003753cb4412d642c8a5954159441918672f7515b862fb5c2cc65e11
base="h123-legacy:${basekey:0:24}"
[ "$("${d[@]}" image inspect --format '{{index .Config.Labels "h123.legacy.key"}}' "$base")" = "$basekey" ] || { echo 'STOP: verified cached image missing/mismatched'; exit 2; }
baseid=$("${d[@]}" image inspect --format '{{.Id}}' "$base")
[ "$("${d[@]}" image inspect --format '{{.Os}}/{{.Architecture}}' "$baseid")" = linux/arm64 ] || exit 2
# Fingerprint source, harness, cached-image identity and package lock; never hash local config or logs.
key=$(python3 - "$baseid" <<'PY'
import hashlib,pathlib,sys
h=hashlib.sha256(sys.argv[1].encode())
for path in sorted([*pathlib.Path('frontend/src').rglob('*'),*pathlib.Path('frontend/public').rglob('*'),*pathlib.Path('tests/h12-harness/performance').glob('*'),pathlib.Path('tests/h12-harness/legacy/network_guard.py'),pathlib.Path('scripts/fixture_zkteco_server.py'),pathlib.Path('frontend/index.html'),pathlib.Path('frontend/package-lock.json'),pathlib.Path('frontend/package.json'),pathlib.Path('frontend/vite.config.ts'),pathlib.Path('frontend/vite.config.js'),pathlib.Path('frontend/tailwind.config.ts'),pathlib.Path('frontend/tsconfig.json'),pathlib.Path('src/AttendanceSystem.Api/Reporting/ReportFileWriter.cs')]):
 if path.is_file() and not path.is_symlink(): h.update(str(path).encode()+b'\0'); h.update(hashlib.sha256(path.read_bytes()).digest())
print(h.hexdigest())
PY
)
run="$logroot/$key"; mkdir -p "$run"; chmod 700 "$run"
echo "Protected evidence: ${run#$root/}"
# Avoid overlapping runs/resume state; lock is a directory removed only by this run.
lock="$run/running.lock"; mkdir "$lock" || { echo 'STOP: active/stale runner lock; inspect before removing'; exit 2; }
cid=''; owner=''
cleanup(){
 if [ -n "$cid" ] && [ "$("${d[@]}" inspect --format '{{index .Config.Labels "h125.owner"}}' "$cid" 2>/dev/null || true)" = "$owner" ]; then "${d[@]}" rm -f "$cid" >>"$run/cleanup.log" 2>&1 || true; fi
 cid=''
}
trap 'cleanup; rmdir "$lock"' EXIT; trap 'exit 130' INT; trap 'exit 143' TERM
image="h125-benchmark:${key:0:24}"
if [ "$("${d[@]}" image inspect --format '{{index .Config.Labels "h125.key"}}' "$image" 2>/dev/null || true)" != "$key" ]; then
 # Build portable backend from the checkpoint and exact PDF candidate using the pinned host SDK and local NuGet cache.
 # No appsettings, user secrets, credentials or local database supplied to the build context.
 stage=$(mktemp -d "$run/build.XXXXXXXX"); mkdir "$stage/source" "$stage/context" "$stage/context/backend"
 python3 - "$stage/source" "$checkpoint" <<'PY'
import pathlib,subprocess,sys,tarfile,io
out=pathlib.Path(sys.argv[1]); ref=sys.argv[2]
paths=subprocess.check_output(['git','ls-tree','-r','--name-only','-z',ref,'src','tools','global.json']).decode().split('\0')[:-1]
paths=[p for p in paths if p=='global.json' or pathlib.Path(p).suffix in ('.cs','.csproj','.png','.html')]
archive=subprocess.check_output(['git','archive',ref,*paths]); allowed=set(paths)
with tarfile.open(fileobj=io.BytesIO(archive)) as t:
 for item in t:
  if item.isdir(): continue
  if not item.isfile() or item.name not in allowed: raise RuntimeError('unexpected source archive member')
  f=out/item.name; f.parent.mkdir(parents=True,exist_ok=True); f.write_bytes(t.extractfile(item).read())
PY
 cp src/AttendanceSystem.Api/Reporting/ReportFileWriter.cs "$stage/source/src/AttendanceSystem.Api/Reporting/ReportFileWriter.cs"
 sdk=/opt/homebrew/opt/dotnet@8/bin/dotnet; cache="$root/.config/dotnet-home/.nuget/packages"
 [ -x "$sdk" ] && [ -d "$cache" ] || { echo 'STOP: exact SDK/cache unavailable'; exit 2; }
 (cd "$stage/source"; [ "$("$sdk" --version)" = 8.0.134 ]; export DOTNET_CLI_HOME="$stage" DOTNET_CLI_TELEMETRY_OPTOUT=1 NUGET_PACKAGES="$cache";
 for p in 'src/AttendanceSystem.Api:api' 'src/AttendanceSystem.Worker:worker' 'tools/AttendanceSystem.Setup:setup'; do
  project=${p%:*}; name=${p#*:}; "$sdk" publish "$project" -c Release --no-self-contained -o "$stage/context/backend/$name" --source "$cache" -m:1 -p:UseSharedCompilation=false -p:NuGetAudit=false -p:DebugType=None;
 done) >"$stage/publish.log" 2>&1 || { echo 'Offline pinned SDK publish failed; inspect protected publish.log'; exit 2; }
 # Strip any generated app configuration; runtime creates its own synthetic config.
 find "$stage/context/backend" -name 'appsettings*.json' -delete
 [ -f "$stage/context/backend/api/runtimes/linux-arm64/native/libSkiaSharp.so" ] || { echo 'STOP: portable Linux ARM64 PDF native asset missing'; exit 2; }
 (cd frontend; node node_modules/vite/bin/vite.js build --outDir "$stage/context/dist" --emptyOutDir) >"$stage/vite.log" 2>&1 || { echo 'Frontend build failed'; exit 2; }
 cp "$harness"/{benchmark.py,seed.psql,plans.psql,runtime.sh,stability.cjs,db_probe.py} "$stage/context/"
 cp tests/h12-harness/legacy/network_guard.py "$stage/context/"
 # Reuse the exact previously validated fixture checksum correction, no vendor guessing.
 python3 - "$stage/context/fixture.py" <<'PY'
from pathlib import Path
import sys
s=Path('scripts/fixture_zkteco_server.py').read_text(); old='    body = struct.pack("<HHHH", command, 0, SESSION, reply) + data'; assert s.count(old)==1
s=s.replace(old,'''    body = bytearray(struct.pack("<HHHH", command, 0, SESSION, reply) + data)
    checksum = sum(int.from_bytes(body[i:i+2], "little") for i in range(0, len(body), 2))
    while checksum > 0xffff:
        checksum = (checksum & 0xffff) + (checksum >> 16)
    struct.pack_into("<H", body, 2, 0xffff - checksum)'''); Path(sys.argv[1]).write_text(s)
PY
 cat > "$stage/context/Dockerfile" <<'DOCKER'
ARG BASE_IMAGE
FROM ${BASE_IMAGE}
COPY backend /opt/h125/backend
COPY dist /opt/h125/dist
COPY benchmark.py seed.psql plans.psql runtime.sh stability.cjs db_probe.py network_guard.py fixture.py /opt/h125/
DOCKER
 "${d[@]}" build --network none --pull=false --platform linux/arm64 --build-arg "BASE_IMAGE=$base" --label "h125.key=$key" --label "h125.base=$baseid" --tag "$image" "$stage/context" >"$stage/image-build.log" 2>&1 || { echo 'Isolated image build failed'; exit 2; }
fi
[ "$("${d[@]}" image inspect --format '{{index .Config.Labels "h125.key"}}' "$image")" = "$key" ]
[ "$("${d[@]}" image inspect --format '{{index .Config.Labels "h125.base"}}' "$image")" = "$baseid" ]
imageid=$("${d[@]}" image inspect --format '{{.Id}}' "$image")
[ "$("${d[@]}" image inspect --format '{{.Os}}/{{.Architecture}}' "$imageid")" = linux/arm64 ]
failed=0
for n in 100 500 1000; do
 # Reuse only a fully successful, hash-verified scale for this exact image.
 if python3 - "$run/$n.accepted.json" "$imageid" <<'PY'
import json,hashlib,pathlib,sys
try:
 m=json.loads(pathlib.Path(sys.argv[1]).read_text()); out=pathlib.Path(m['path']); assert m['image']==sys.argv[2]
 expected={'http.json','stability.json','query-plans.log','isolation.log','seed.log','resources-before.txt','resources-after.txt','db-recovery.log','db-down.log','results-status.txt','complete','container-state.json'}
 assert set(m['hashes'])==expected and out.resolve().parent==pathlib.Path(sys.argv[1]).resolve().parent and out.name.startswith(pathlib.Path(sys.argv[1]).name.split('.')[0]+'.')
 assert all(hashlib.sha256((out/name).read_bytes()).hexdigest()==digest for name,digest in m['hashes'].items())
except Exception: sys.exit(1)
PY
 then echo "$n employees: verified completed run reused"; continue; fi
 out=$(mktemp -d "$run/$n.XXXXXXXX"); owner=$(openssl rand -hex 12)
 cid=$("${d[@]}" create --init --name "h125-$owner" --label "h125.owner=$owner" --network none --memory 4g --cpus 2 --pids-limit 512 --shm-size 512m --security-opt no-new-privileges --mount "type=bind,source=$out,target=/evidence" --entrypoint /usr/bin/timeout "$imageid" --signal=TERM --kill-after=10s 25m /bin/bash /opt/h125/runtime.sh "$n" 2>"$out/create.stderr") || { failed=1; cid=''; continue; }
 [[ "$cid" =~ ^[a-f0-9]{64}$ ]] || exit 2
 [ "$("${d[@]}" inspect --format '{{.HostConfig.NetworkMode}}/{{.HostConfig.Privileged}}' "$cid")" = none/false ] || exit 2
 echo "$n employees: running isolated benchmark"
 rc=0; "${d[@]}" start -a "$cid" >"$out/container.log" 2>&1 || rc=$?
 "${d[@]}" inspect --format '{{json .State}}' "$cid" >"$out/container-state.json"
 cleanup
 if [ "$rc" = 0 ] && python3 - "$out" "$imageid" "$run/$n.accepted.json" <<'PY'
import json,hashlib,pathlib,sys
p=pathlib.Path(sys.argv[1]); state=json.loads((p/'container-state.json').read_text()); assert state['ExitCode']==0 and not state['OOMKilled']; assert (p/'complete').is_file()
metrics=json.loads((p/'http.json').read_text()); assert len(metrics)==14 and all(x['errors']==0 for x in metrics)
assert len(json.loads((p/'stability.json').read_text())['observations'])==8
names=['http.json','stability.json','query-plans.log','isolation.log','seed.log','resources-before.txt','resources-after.txt','db-recovery.log','db-down.log','results-status.txt','complete','container-state.json']
m={'image':sys.argv[2],'path':str(p),'hashes':{n:hashlib.sha256((p/n).read_bytes()).hexdigest() for n in names}}
target=pathlib.Path(sys.argv[3]); tmp=target.with_suffix('.tmp'); tmp.write_text(json.dumps(m,indent=2)); tmp.replace(target)
PY
 then echo "$n employees: configured probes completed"; else echo "$n employees: PARTIAL/failed; inspect ${out#$root/}"; failed=1; fi
done
exit "$failed"
