#!/bin/bash
set -euo pipefail
umask 077
unset DOCKER_HOST DOCKER_CONTEXT DOCKER_TLS_VERIFY DOCKER_CERT_PATH PYTHONOPTIMIZE
cd "$(dirname "$0")/../../.."; root=$PWD
export PATH=/opt/homebrew/bin:/usr/local/bin:/usr/bin:/bin:/usr/sbin:/sbin
[ "$#" = 0 ] || { echo 'Only h09-discovery recovery is authorized'; exit 2; }
[ "$(git branch --show-current)" = feature/smart-device-discovery ] && [ "$(git rev-parse HEAD)" = 542c1aaa5fb411d0ac2869dd35feef8eda399957 ] || exit 2
python3 tests/h12-harness/browser/evidence.py
python3 .config/h123/legacy/accepted.py verify
python3 tests/h12-harness/browser-final/verify.py
run="$(mktemp -d "$root/.config/logs/h12/h123k-local.XXXXXXXX")"
echo "Protected final discovery evidence: ${run#$root/}"
ctx=$(docker context show); endpoint=$(docker context inspect "$ctx" --format '{{.Endpoints.docker.Host}}')
[[ "$endpoint" == unix:///* ]] || { echo 'Remote Docker refused'; exit 2; }
d=(docker --context "$ctx")
"${d[@]}" info --format '{{.ServerVersion}}' >"$run/docker-preflight.log" 2>&1 || { echo 'Local Docker unavailable; no runtime attempted'; exit 2; }
base=sha256:a806f8e9f1e4cfef9b84ba17590225787c95be85b28cc497bb9d1e9f1be8d1b7
prior=19c98fe8755135c20a2683df4e1a2f417df42b36e1a7f83667702d052872b529
parent=sha256:3c3256d2673189a0c40733469ad13c07e45e2d2a3278bf86212c6fe29065f3ca
[ "$("${d[@]}" image inspect --format '{{.Id}}/{{.Os}}/{{.Architecture}}/{{index .Config.Labels "h123j.key"}}/{{index .Config.Labels "h123j.parent"}}' "$base")" = "$base/linux/arm64/$prior/$parent" ] || { echo 'Exact H12.3J image missing or provenance mismatch; restore cached image'; exit 2; }
lock="$root/.config/h123i/a3a26ec5f9b6e0bd151dc15b02a46ba03f6af9bf930ff1235265253c928d68af/running.lock"
mkdir "$lock" || { echo 'Browser runner lock present; check existing process'; exit 2; }
trap 'rmdir "$lock" 2>/dev/null || true' EXIT
trap 'exit 130' INT; trap 'exit 143' TERM
key=$(python3 - <<'PYKEY'
import pathlib,hashlib
p=pathlib.Path('tests/h12-harness/browser-final')
h=hashlib.sha256(b'sha256:a806f8e9f1e4cfef9b84ba17590225787c95be85b28cc497bb9d1e9f1be8d1b7')
for f in sorted(p.iterdir()):
 if f.is_file():
  assert not f.is_symlink();h.update(f.name.encode()+b'\0'+f.read_bytes())
print(h.hexdigest())
PYKEY
)
cache="$root/.config/h123k/$key"; mkdir -p "$cache"
image="h123k-discovery:${key:0:24}"
if ! "${d[@]}" image inspect "$image" >"$run/image-inspect.json" 2>/dev/null; then
 python3 tests/h12-harness/browser-final/stage.py "$run/context" >"$run/stage.log" 2>&1
 node --check "$run/context/h09-discovery.mjs" >>"$run/stage.log" 2>&1
 tag=h123k-accepted-base:verified
 existing=$("${d[@]}" image inspect --format '{{.Id}}' "$tag" 2>/dev/null || true)
 if [ -z "$existing" ]; then "${d[@]}" image tag "$base" "$tag"; else [ "$existing" = "$base" ] || exit 2; fi
 cat >"$run/context/Dockerfile" <<'DOCKER'
FROM h123k-accepted-base:verified
COPY h09-discovery.mjs /opt/legacy/frontend/e2e/h09-discovery.mjs
DOCKER
 "${d[@]}" build --network none --pull=false --platform linux/arm64 --label "h123k.key=$key" --label "h123k.parent=$base" -t "$image" "$run/context" >"$run/image-build.log" 2>&1
fi
[ "$("${d[@]}" image inspect --format '{{.Os}}/{{.Architecture}}/{{index .Config.Labels "h123k.key"}}/{{index .Config.Labels "h123k.parent"}}' "$image")" = "linux/arm64/$key/$base" ] || exit 2
image_id=$("${d[@]}" image inspect --format '{{.Id}}' "$image")
printf '%s\n' "$image_id" >"$run/image-id"
marker="$cache/h09-discovery.json"
if [ -f "$marker" ]; then
 python3 tests/h12-harness/browser/receipt.py verify "$marker" "$image_id"
 echo 'h09-discovery preserved PASS'
 exit 0
fi
# New isolated container for each suite. Only the unique output directory is mounted.
cid=''; owner=''
cleanup(){
 if [ -n "$cid" ] && [ "$("${d[@]}" inspect --format '{{index .Config.Labels "h123.legacy.owner"}}' "$cid" 2>/dev/null || true)" = "$owner" ]; then
  "${d[@]}" rm -f "$cid" >>"$run/cleanup.log" 2>&1 || true
 fi
 cid=''
}
trap 'cleanup; rmdir "$lock" 2>/dev/null || true' EXIT; trap 'exit 130' INT; trap 'exit 143' TERM
run_suite(){
 local name="$1" out="$run/$1" create_rc=0 attach_rc=0 state_rc=0 container_rc=2 status='' network='' privileged=''
 mkdir "$out" || return 2
 owner="$(openssl rand -hex 12)" || return 2
 # Always preserve CLI diagnostics, including create/start failures before the
 # container's filesystem is initialized. Only preflight is traced: regular
 # suites may generate synthetic credentials, so never xtrace their commands.
 "${d[@]}" create --init --name "h123c-$owner" --label "h123.legacy.owner=$owner" --network none --cap-add NET_ADMIN --security-opt no-new-privileges --shm-size=1g --mount "type=bind,source=$out,target=/evidence" --entrypoint /bin/bash "$image_id" -c '
   printf "Runtime entry: suite=%s\n" "$1" >&2
   if [ "$1" = preflight ]; then
     printf "preflight initial identity and namespace:\n" >&2
     id >&2; uname -m >&2
     if [ -f /.dockerenv ]; then echo "dockerenv=present" >&2; else echo "dockerenv=missing" >&2; fi
     ls -ld /evidence /sys/class/net >&2
     printf "interfaces:\n" >&2; ls -1 /sys/class/net >&2
     printf "IPv4 default routes:\n" >&2; ip -4 route show default >&2
     printf "IPv6 default routes:\n" >&2; ip -6 route show default >&2
     exec /usr/bin/timeout --signal=TERM --kill-after=10s 30m /bin/bash -x /opt/legacy/runtime.sh "$@"
   fi
   exec /usr/bin/timeout --signal=TERM --kill-after=10s 30m /bin/bash /opt/legacy/runtime.sh "$@"
 ' h123-legacy "$name" >"$out/create.stdout" 2>"$out/create.stderr" || create_rc=$?
 printf 'create_exit=%s\n' "$create_rc" >"$out/exit-codes.log"
 cid="$(cat "$out/create.stdout")"
 if [ "$create_rc" != 0 ] || ! [[ "$cid" =~ ^[a-f0-9]{64}$ ]]; then
  echo 'Container create failed or returned invalid ID; see create.stderr' >&2
  if ! [[ "$cid" =~ ^[a-f0-9]{64}$ ]]; then cid=''; fi
  return 2
 fi
 network="$("${d[@]}" inspect --format '{{.HostConfig.NetworkMode}}' "$cid" 2>>"$out/startup.stderr")" || { cleanup; return 2; }
 privileged="$("${d[@]}" inspect --format '{{.HostConfig.Privileged}}' "$cid" 2>>"$out/startup.stderr")" || { cleanup; return 2; }
 printf 'network=%s\nprivileged=%s\n' "$network" "$privileged" >"$out/container-config.log"
 if [ "$network" != none ] || [ "$privileged" != false ]; then
  echo 'Container isolation configuration refused' >>"$out/startup.stderr"
  cleanup; return 2
 fi
 echo "$name START"
 "${d[@]}" start -a "$cid" >"$out/container.log" 2>>"$out/startup.stderr" || attach_rc=$?
 # Capture Docker's state before owned cleanup, even if no process ever started.
 "${d[@]}" inspect --format '{{json .State}}' "$cid" >"$out/container-state.json" 2>>"$out/state.stderr" || state_rc=$?
 "${d[@]}" logs "$cid" >"$out/daemon-container.log" 2>"$out/daemon-container.stderr" || true
 if [ "$state_rc" = 0 ]; then
  status="$("${d[@]}" inspect --format '{{.State.Status}}' "$cid" 2>>"$out/state.stderr")" || status=''
  container_rc="$("${d[@]}" inspect --format '{{.State.ExitCode}}' "$cid" 2>>"$out/state.stderr")" || container_rc=2
 fi
 printf 'attach_exit=%s\nstate_inspect_exit=%s\ncontainer_status=%s\ncontainer_exit=%s\n' "$attach_rc" "$state_rc" "$status" "$container_rc" >>"$out/exit-codes.log"
 cleanup
 if [ "$attach_rc" != 0 ]; then return "$attach_rc"; fi
 [ "$state_rc" = 0 ] && [ "$status" = exited ] && [[ "$container_rc" =~ ^[0-9]+$ ]] && [ "$container_rc" -le 255 ] || return 2
 return "$container_rc"
}
run_suite preflight || { echo 'Shared namespace/runtime preflight failed; no suite launched'; exit 2; }
rc=0; run_suite h09-discovery || rc=$?
if [ "$rc" = 0 ] && [ -f "$run/h09-discovery/suite-complete" ]; then
 # All ten original explicit checks must be present before accepting the final suite.
 python3 - "$run/h09-discovery/browser.log" <<'PYCOUNT'
import pathlib,re,sys
b=pathlib.Path(sys.argv[1]).read_text()
assert len(re.findall(r'^PASS ',b,re.M))==10
assert 'PASS return to Device Control Center overview' in b
assert 'PASS scan cancellation is supported' in b
PYCOUNT
 python3 tests/h12-harness/browser/receipt.py record "$marker" "$image_id" "$run/h09-discovery"
 echo 'h09-discovery PASS' | tee -a "$run/results.txt"
else
 echo "h09-discovery FAILED/BLOCKED exit=$rc" | tee -a "$run/results.txt"; exit 1
fi
