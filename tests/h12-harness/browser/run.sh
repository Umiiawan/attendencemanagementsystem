#!/bin/bash
set -euo pipefail
umask 077
unset DOCKER_HOST DOCKER_CONTEXT DOCKER_TLS_VERIFY DOCKER_CERT_PATH PYTHONOPTIMIZE
cd "$(dirname "$0")/../../.."; root=$PWD
export PATH=/opt/homebrew/bin:/usr/local/bin:/usr/bin:/bin:/usr/sbin:/sbin
[ "$(git branch --show-current)" = feature/smart-device-discovery ] && [ "$(git rev-parse HEAD)" = 542c1aaa5fb411d0ac2869dd35feef8eda399957 ] || exit 2
python3 tests/h12-harness/browser/evidence.py
python3 .config/h123/legacy/accepted.py verify
run="$(mktemp -d "$root/.config/logs/h12/h123i-local.XXXXXXXX")"
echo "Protected browser evidence: ${run#$root/}"
ctx=$(docker context show); endpoint=$(docker context inspect "$ctx" --format '{{.Endpoints.docker.Host}}')
[[ "$endpoint" == unix:///* ]] || { echo 'Remote Docker refused'; exit 2; }
d=(docker --context "$ctx")
"${d[@]}" info --format '{{.ServerVersion}}' >"$run/docker-preflight.log" 2>&1 || { echo 'Local Docker unavailable; no runtime attempted'; exit 2; }
legacy=sha256:74bddbbad3e2fb121ac1b2f519c2c4cb3d4560ce9a0f5aa1e0ff5efa52560e6d
security=sha256:b8294807e3bb1fb42554fb66f67953dd9aa767522e3988c85ef72a9ff0da9350
[ "$("${d[@]}" image inspect --format '{{.Id}}/{{.Os}}/{{.Architecture}}/{{index .Config.Labels "h123.guard.key"}}' "$legacy")" = "$legacy/linux/arm64/ce636208727f007cf5b59d2fa247067fabf6df0a72840c79812bdb5d1f0d6089" ] || exit 2
[ "$("${d[@]}" image inspect --format '{{.Id}}/{{.Os}}/{{.Architecture}}/{{index .Config.Labels "h127a.key"}}' "$security")" = "$security/linux/arm64/6eda61bb812b4d56dce3378c2f905232b422e9b54522651003f451867a5f76de" ] || exit 2
# Current frontend compilation is isolated from the prior historical dist.
# Reuse exact build + image using source and harness hashes, not only tags.
key=$(python3 tests/h12-harness/browser/source-key.py)
cache="$root/.config/h123i/$key"; mkdir -p "$cache"
lock="$cache/running.lock"; mkdir "$lock" || { echo 'Runner lock present'; exit 2; }
trap 'rmdir "$lock" 2>/dev/null || true' EXIT
image="h123i-current:${key:0:24}"
if ! "${d[@]}" image inspect "$image" >"$run/image-inspect.json" 2>/dev/null; then
 (cd frontend; ./node_modules/.bin/tsc --noEmit -p tsconfig.json && ./node_modules/.bin/vite build --outDir "$run/dist" --emptyOutDir) >"$run/frontend-build.log" 2>&1
 python3 tests/h12-harness/browser/stage.py "$run/context" "$run/dist" >"$run/stage.log" 2>&1
 for f in "$run/context/e2e/"*.mjs; do node --check "$f" >>"$run/stage.log" 2>&1; done
 bash -n "$run/context/runtime.sh"
 [ "$(python3 tests/h12-harness/browser/source-key.py)" = "$key" ] || { echo "Source changed during build"; exit 2; }
 # Assign unique local aliases only to exact, previously accepted immutable IDs.
 for pair in "h123i-legacy-base:verified $legacy" "h123i-security-base:verified $security"; do
   read -r tag id <<<"$pair"
   existing=$("${d[@]}" image inspect --format '{{.Id}}' "$tag" 2>/dev/null || true)
   if [ -z "$existing" ]; then "${d[@]}" image tag "$id" "$tag"; else [ "$existing" = "$id" ] || exit 2; fi
 done
 cat >"$run/context/Dockerfile" <<'DOCKER'
FROM h123i-security-base:verified AS current
FROM h123i-legacy-base:verified
COPY --from=current /opt/h125/backend/api/ /opt/backend/api/
COPY --from=current /opt/h125/backend/worker/ /opt/backend/worker/
COPY --from=current /opt/h125/backend/setup/ /opt/backend/setup/
COPY runtime.sh network_guard.py fixture_zkteco_server.py seed.py enroll.py /opt/legacy/
COPY e2e/ /opt/legacy/frontend/e2e/
COPY dist/ /opt/h123i/dist/
COPY installer/ /opt/legacy/installer/
RUN rm -rf /opt/legacy/frontend/dist && mv /opt/h123i/dist /opt/legacy/frontend/dist
DOCKER
 "${d[@]}" build --network none --pull=false --platform linux/arm64 --label "h123i.key=$key" --label "h123i.legacy=$legacy" --label "h123i.security=$security" -t "$image" "$run/context" >"$run/image-build.log" 2>&1
fi
[ "$("${d[@]}" image inspect --format '{{.Os}}/{{.Architecture}}/{{index .Config.Labels "h123i.key"}}/{{index .Config.Labels "h123i.legacy"}}/{{index .Config.Labels "h123i.security"}}' "$image")" = "linux/arm64/$key/$legacy/$security" ] || exit 2
image_id=$("${d[@]}" image inspect --format '{{.Id}}' "$image")
printf '%s\n' "$image_id" >"$run/image-id"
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
run_suite preflight || { echo 'Shared namespace/runtime preflight failed; no suites launched'; exit 2; }
if [ "$#" = 0 ]; then set -- h074-worker-attendance h09-auth sprint-c sprint-d phase6 h074-regression h09-discovery h09-fingerprinting h09-incomplete h09-verified h094-dahua sprint-e sprint-f current-source; fi
allrc=0
for suite in "$@"; do
 case "$suite" in h074-worker-attendance|h09-auth|sprint-c|sprint-d|phase6|h074-regression|h09-discovery|h09-fingerprinting|h09-incomplete|h09-verified|h094-dahua|sprint-e|sprint-f|current-source);; *) echo 'Unknown suite refused'; exit 2;; esac
 marker="$cache/$suite.json"
 if [ -f "$marker" ]; then
   python3 tests/h12-harness/browser/receipt.py verify "$marker" "$image_id" || exit 2
   echo "$suite preserved PASS" | tee -a "$run/results.txt"; continue
 fi
 rc=0; run_suite "$suite" || rc=$?
 if [ "$rc" = 0 ] && [ -f "$run/$suite/suite-complete" ]; then
   python3 tests/h12-harness/browser/receipt.py record "$marker" "$image_id" "$run/$suite"
   echo "$suite PASS" | tee -a "$run/results.txt"
 else
   allrc=1; echo "$suite FAILED/BLOCKED exit=$rc" | tee -a "$run/results.txt"
   if [ ! -f "$run/$suite/browser.log" ] || grep -Eq 'browserType.launch:|Executable doesn.t exist|Host system is missing dependencies' "$run/$suite/browser.log"; then break; fi
 fi
done
exit "$allrc"
