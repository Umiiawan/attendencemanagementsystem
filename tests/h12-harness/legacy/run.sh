#!/bin/bash
# H12.3C — only disposable Linux containers; never connect a legacy test to host services.
set -euo pipefail
umask 077
cd "$(dirname "$0")/../../.."
root="$PWD"; work="$root/.config/h123/legacy"
export PATH="/opt/homebrew/bin:/usr/local/bin:/usr/bin:/bin:/usr/sbin:/sbin"
python3 .config/h123/visual-resume.py verify
python3 "$work/accepted.py" verify
# H12.3H: approved exact boot-script delta; preserve old evidence fingerprint.
# Check the new canonical source snapshot, then independently verify staged
# base context and exact image/overlay identities below.
[ "$(git branch --show-current)" = feature/smart-device-discovery ] || exit 2
python3 "$work/checkpoint.py" verify
unset DOCKER_HOST DOCKER_CONTEXT DOCKER_TLS_VERIFY DOCKER_CERT_PATH
ctx="$(docker context show)"
endpoint="$(docker context inspect "$ctx" --format '{{.Endpoints.docker.Host}}')"
[[ "$endpoint" == unix:///* ]] || { echo 'Remote Docker refused'; exit 2; }
d=(docker --context "$ctx")
run="$(mktemp -d "$root/.config/logs/h12/h123c-local.XXXXXXXX")"
echo "Protected logs: ${run#$root/}"
"${d[@]}" info --format '{{.ServerVersion}}' >"$run/docker-preflight.log" 2>&1 || { echo 'Local Docker unavailable'; exit 1; }
# Bind suite cache to exact protected harness and accepted inputs. No host repository mounts at runtime.
key="$(python3 - <<'PY'
import pathlib,hashlib
h=hashlib.sha256()
for f in sorted(pathlib.Path('.config/h123/legacy').glob('*')):
 if f.is_file():
  h.update(f.name.encode()+b'\0');h.update(f.read_bytes())
h.update(pathlib.Path('.config/h123/fingerprint').read_bytes())
print(h.hexdigest())
PY
)"
# H12.3E: host-only diagnostics must not invalidate the verified image.
# Compare the complete staged context (paths, modes, bytes), not merely a tag.
stage="$run/build-context"; mkdir "$stage"
python3 "$work/stage.py" "$stage" >"$run/stage.log" 2>&1 || { echo 'Staging failed; inspect stage.log'; exit 1; }
# Compare every original build input using the preserved old runtime, then derive
# a narrow runtime/test/boot-script overlay from the verified base.
overlay="$run/guard-context"; mkdir "$overlay"
cp -p "$work/runtime.sh" "$work/network_guard.py" "$overlay/"
python3 "$work/overlay.py" "$stage" "$overlay" >>"$run/stage.log" 2>&1 || { echo "Overlay contract mismatch; inspect stage.log"; exit 2; }
original_runtime="$root/.config/logs/h12/h123c-local.U4sYbPnM/build-context/runtime.sh"
[ -f "$original_runtime" ] || { echo 'Original runtime build evidence missing'; exit 2; }
cp -p "$original_runtime" "$stage/runtime.sh"
context_key="$(python3 - "$stage" <<'PYCTX'
from pathlib import Path
import hashlib,sys,stat
h=hashlib.sha256();root=Path(sys.argv[1])
for f in sorted(root.rglob('*')):
 if f.is_symlink(): raise RuntimeError('Unexpected build-context symlink')
 if f.is_file():
  h.update(str(f.relative_to(root)).encode()+b'\0')
  h.update(str(stat.S_IMODE(f.stat().st_mode)).encode()+b'\0')
  h.update(hashlib.sha256(f.read_bytes()).digest())
print(h.hexdigest())
PYCTX
)"
verified_context=baa98ada7b014283c46efe81046aaaa7ddaa6c109281817a99354c1cdf9297b8
verified_image_key=549e6f52003753cb4412d642c8a5954159441918672f7515b862fb5c2cc65e11
printf 'context_sha256=%s\nrunner_key=%s\n' "$context_key" "$key" >"$run/image-reuse.log"
if [ "$context_key" != "$verified_context" ]; then
 echo 'Build inputs changed since accepted image; reassess before rebuilding.' | tee -a "$run/image-reuse.log"
 exit 2
fi
image="h123-legacy:${verified_image_key:0:24}"
label="$("${d[@]}" image inspect --format '{{index .Config.Labels "h123.legacy.key"}}' "$image" 2>>"$run/image-reuse.log")" || { echo 'Verified image unavailable; no automatic rebuild.'; exit 2; }
[ "$label" = "$verified_image_key" ] || { echo 'Verified image label mismatch; refusing reuse.'; exit 2; }
image_id="$("${d[@]}" image inspect --format '{{.Id}}' "$image" 2>>"$run/image-reuse.log")" || exit 2
[[ "$image_id" =~ ^sha256:[a-f0-9]{64}$ ]] || exit 2
[ "$("${d[@]}" image inspect --format '{{.Os}}/{{.Architecture}}' "$image_id" 2>>"$run/image-reuse.log")" = linux/arm64 ] || { echo 'Legacy image architecture mismatch'; exit 2; }
printf 'image=%s\nimage_id=%s\nreused=true\n' "$image" "$image_id" >>"$run/image-reuse.log"
echo "Reusing verified base image: $image"
base_image="$image"; base_id="$image_id"
cat >"$overlay/Dockerfile" <<'DOCKER'
ARG BASE_IMAGE
FROM ${BASE_IMAGE}
COPY runtime.sh network_guard.py fixture_zkteco_server.py seed.py /opt/legacy/
COPY frontend/ /opt/legacy/frontend/
DOCKER
guard_key="$(python3 - "$overlay" "$base_id" <<'PYGUARD'
import hashlib,pathlib,sys,stat
h=hashlib.sha256(sys.argv[2].encode())
root=pathlib.Path(sys.argv[1])
for f in sorted(root.rglob('*')):
 if not f.is_file(): continue
 h.update(str(f.relative_to(root)).encode()+b'\0');h.update(str(stat.S_IMODE(f.stat().st_mode)).encode()+b'\0');h.update(f.read_bytes())
print(h.hexdigest())
PYGUARD
)"
image="h123-legacy-guard:${guard_key:0:24}"
if [ "$("${d[@]}" image inspect --format '{{index .Config.Labels "h123.guard.key"}}' "$image" 2>>"$run/image-reuse.log" || true)" != "$guard_key" ]; then
  # No remote base pull, restore/publish or package installs: only narrow COPY overlay.
  "${d[@]}" build --network none --pull=false --platform linux/arm64 --build-arg "BASE_IMAGE=$base_image" \
    --label "h123.guard.key=$guard_key" --label "h123.guard.base=$base_id" --tag "$image" "$overlay" >"$run/guard-build.log" 2>&1 || { echo 'Guard overlay build failed; inspect guard-build.log.'; exit 1; }
fi
[ "$("${d[@]}" image inspect --format '{{index .Config.Labels "h123.guard.key"}}' "$image")" = "$guard_key" ] || exit 2
[ "$("${d[@]}" image inspect --format '{{index .Config.Labels "h123.guard.base"}}' "$image")" = "$base_id" ] || exit 2
image_id="$("${d[@]}" image inspect --format '{{.Id}}' "$image")"
[[ "$image_id" =~ ^sha256:[a-f0-9]{64}$ ]] || exit 2
[ "$("${d[@]}" image inspect --format '{{.Os}}/{{.Architecture}}' "$image_id")" = linux/arm64 ] || exit 2
printf 'guard_image=%s\nguard_image_id=%s\nguard_key=%s\n' "$image" "$image_id" "$guard_key" >>"$run/image-reuse.log"
# New isolated container for each suite. Only the unique output directory is mounted.
cid=''; owner=''
cleanup(){
 if [ -n "$cid" ] && [ "$("${d[@]}" inspect --format '{{index .Config.Labels "h123.legacy.owner"}}' "$cid" 2>/dev/null || true)" = "$owner" ]; then
  "${d[@]}" rm -f "$cid" >>"$run/cleanup.log" 2>&1 || true
 fi
 cid=''
}
trap cleanup EXIT; trap 'exit 130' INT; trap 'exit 143' TERM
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
run_suite preflight || { echo "Network namespace/runtime preflight failed; inspect ${run#$root/}/preflight/{exit-codes.log,startup.stderr,container-state.json,daemon-container.stderr}. No browser suites launched."; exit 1; }
# Resume manifest keyed by exact runtime image and harness. Passed suite logs are not repeated.
markers="$root/.config/logs/h12/h123c-passed-$key"; mkdir -p "$markers"
allrc=0
# H12.3G: execute representative shared-root checks first, not all 12 failures.
if [ "$#" = 0 ]; then set -- sprint-a h074-worker-attendance h09-auth; fi
for suite in "$@"; do
 case "$suite" in sprint-a|sprint-c|sprint-d|phase6|h074-regression|h074-worker-attendance|h09-discovery|h09-auth|h09-fingerprinting|h09-incomplete|h09-verified|h094-dahua);; *) echo 'Unknown suite refused'; exit 2;; esac
done
for suite in "$@"; do
 marker="$markers/$suite.json"
 if [ "$suite" = sprint-a ] && [ ! -f "$marker" ] && [ "$image_id" = sha256:74bddbbad3e2fb121ac1b2f519c2c4cb3d4560ce9a0f5aa1e0ff5efa52560e6d ]; then
  python3 "$work/checkpoint.py" resume "$image_id" "$marker" || exit 2
 fi
 if [ -f "$marker" ]; then
  python3 - "$marker" "$image_id" "$root" <<'PY' || exit 2
import pathlib,hashlib,json,sys
m=json.loads(pathlib.Path(sys.argv[1]).read_text());root=pathlib.Path(sys.argv[3])
assert m['image']==sys.argv[2]
p=root/m['path']; assert p.is_dir() and p.resolve()==p
for f,expected in m['hashes'].items(): assert hashlib.sha256((p/f).read_bytes()).hexdigest()==expected
assert (p/'suite-complete').is_file()
PY
  echo "$suite preserved PASS"; printf '%s preserved PASS\n' "$suite" >>"$run/results.txt"; continue
 fi
 rc=0; run_suite "$suite" || rc=$?
 out="$run/$suite"
 if [ "$rc" = 0 ] && [ -f "$out/suite-complete" ]; then
  python3 - "$marker" "$image_id" "$out" "$root" <<'PY'
import pathlib,hashlib,json,sys
p=pathlib.Path(sys.argv[3]);root=pathlib.Path(sys.argv[4])
hashes={f:hashlib.sha256((p/f).read_bytes()).hexdigest() for f in ['browser.log','isolation.log','suite-complete']}
pathlib.Path(sys.argv[1]).write_text(json.dumps({'image':sys.argv[2],'path':str(p.relative_to(root)),'hashes':hashes})+'\n')
PY
  echo "$suite PASS" | tee -a "$run/results.txt"
 else
  echo "$suite FAILED/BLOCKED exit=$rc; see protected logs" | tee -a "$run/results.txt"
  allrc=1
  # A failed browser launch or common startup is a shared runtime blocker; don't retry 11 more times.
  if [ ! -f "$out/browser.log" ] || grep -Eq 'browserType.launch:|Executable doesn.t exist|Host system is missing dependencies' "$out/browser.log"; then
   echo 'Common runtime/setup blocker; stopping remaining launches.' | tee -a "$run/results.txt"
   break
  fi
 fi
done
echo 'sprint-e and sprint-f: deferred licensing harness/contract migration; not counted as passed.'
exit "$allrc"
