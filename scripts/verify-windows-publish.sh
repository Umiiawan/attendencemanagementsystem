#!/usr/bin/env bash
# Cross-publishes the self-contained Windows x64 candidates from macOS/Linux for packaging verification.
# This does NOT compile or execute the Inno Setup installer; run the Windows workflow for that.
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
OUT="${H081_PUBLISH_DIR:-$ROOT/release/h081/windows-publish}"
MANIFEST="${H081_MANIFEST:-$ROOT/release/h081/build-manifest.json}"
PG_ZIP="${PG_ZIP:-$ROOT/installer/postgres/postgresql-16.16-1-windows-x64-minimal.zip}"
VC_REDIST="${VC_REDIST:-$ROOT/installer/postgres/VC_redist.x64.exe}"

rm -rf "$OUT"
mkdir -p "$OUT" "$(dirname "$MANIFEST")"
for entry in pgsql/bin/initdb.exe pgsql/bin/pg_ctl.exe pgsql/bin/pg_dump.exe pgsql/bin/pg_restore.exe pgsql/share/timezone/UTC; do
  if ! unzip -l "$PG_ZIP" "$entry" >/dev/null 2>&1; then
    echo "PostgreSQL payload missing $entry" >&2
    exit 1
  fi
done

dotnet publish "$ROOT/src/AttendanceSystem.Api/AttendanceSystem.Api.csproj" -c Release -r win-x64 --self-contained true -p:DebugType=None -p:DebugSymbols=false -o "$OUT/api" >/dev/null
dotnet publish "$ROOT/src/AttendanceSystem.Worker/AttendanceSystem.Worker.csproj" -c Release -r win-x64 --self-contained true -p:DebugType=None -p:DebugSymbols=false -o "$OUT/worker" >/dev/null
dotnet publish "$ROOT/tools/AttendanceSystem.Setup/AttendanceSystem.Setup.csproj" -c Release -r win-x64 --self-contained true -p:DebugType=None -p:DebugSymbols=false -p:DefineConstants=CUSTOMER_BUILD -o "$OUT/setup" >/dev/null

(cd "$ROOT/frontend" && npm ci >/dev/null && npx tsc -b && npm run build >/dev/null)
mkdir -p "$OUT/api/wwwroot"
cp -R "$ROOT/frontend/dist/." "$OUT/api/wwwroot/"

for file in api/AttendanceSystem.Api.exe worker/AttendanceSystem.Worker.exe setup/AttendanceSystem.Setup.exe api/wwwroot/index.html; do
  [ -f "$OUT/$file" ] || { echo "Missing published file: $file" >&2; exit 1; }
done
find "$OUT" -type f -iname 'libSkiaSharp.dll' | grep -q . || { echo 'libSkiaSharp.dll missing from Windows publish' >&2; exit 1; }
if find "$OUT" -type f \( -iname 'libSkiaSharp.so' -o -iname 'libSkiaSharp.dylib' \) | grep -q .; then echo 'Non-Windows SkiaSharp native assets were published' >&2; exit 1; fi
find "$OUT" -type f -iname 'appsettings.Development.json' | grep -q . && { echo 'Development settings were published' >&2; exit 1; }
find "$OUT" -type d \( -name employee_photos -o -name attendance_snapshots -o -name backups -o -name logs \) | grep -q . && { echo 'Mutable data directories were published' >&2; exit 1; }
find "$OUT" -type f \( -name '*.lic' -o -name 'private*.pem' \) | grep -q . && { echo 'Private/license material was published' >&2; exit 1; }

python3 - "$OUT" "$MANIFEST" "$PG_ZIP" "$VC_REDIST" "$ROOT" <<'PY'
import hashlib, json, pathlib, subprocess, sys
out, manifest, pg_zip, vc, repo = map(pathlib.Path, sys.argv[1:])
def sha(path):
    h = hashlib.sha256()
    with open(path, 'rb') as f:
        for chunk in iter(lambda: f.read(1 << 20), b''):
            h.update(chunk)
    return h.hexdigest()
def rel(path):
    return path.relative_to(repo).as_posix()
def size(path):
    return sum(f.stat().st_size for f in path.rglob('*') if f.is_file())
def version(path):
    return json.load(open(path / 'AttendanceSystem.Api.runtimeconfig.json'))['runtimeOptions']['includedFrameworks'][0]['version']
checksum_file = out / 'SHA256SUMS.txt'
checksum_file.write_text(''.join(f"{sha(path)}  {path.relative_to(out).as_posix()}\n" for path in sorted(out.rglob('*')) if path.is_file() and path != checksum_file))
manifest.write_text(json.dumps({
    'schemaVersion': 1,
    'product': 'Attendance System',
    'installerVersion': '1.2.0',
    'target': 'win-x64',
    'status': 'windows-publish-prepared; installer compilation and Windows runtime acceptance pending',
    'sourceCommit': subprocess.run(['git', '-C', str(repo), 'rev-parse', 'HEAD'], capture_output=True, text=True).stdout.strip(),
    'runtime': {'dotnet': 'net8.0 self-contained win-x64', 'bundledRuntimeVersion': version(out / 'api'), 'nodeRuntimeRequired': False},
    'artifacts': {
        'api': {'path': rel(out / 'api'), 'files': sum(1 for _ in (out / 'api').rglob('*') if _.is_file()), 'bytes': size(out / 'api')},
        'worker': {'path': rel(out / 'worker'), 'files': sum(1 for _ in (out / 'worker').rglob('*') if _.is_file()), 'bytes': size(out / 'worker')},
        'setup': {'path': rel(out / 'setup'), 'files': sum(1 for _ in (out / 'setup').rglob('*') if _.is_file()), 'bytes': size(out / 'setup')},
        'checksums': rel(checksum_file),
        'installer': {'status': 'pending; Windows + Inno Setup 6 required'}
    },
    'postgresql': {'version': '16.16', 'payload': rel(pg_zip), 'sha256': sha(pg_zip), 'backupTools': ['pg_dump.exe', 'pg_restore.exe']},
    'vcRuntime': {'file': rel(vc), 'sha256': sha(vc)},
    'skiaSharp': {'version': '2.88.8', 'nativeLibrary': 'libSkiaSharp.dll'},
    'installer': {'status': 'pending; build with installer/build-installer.ps1 on Windows', 'artifact': 'release/customer/AttendanceSystem-Setup-x64.exe'},
    'offline': True
}, indent=2) + '\n')
print(json.dumps({'api_files': sum(1 for _ in (out / 'api').rglob('*') if _.is_file()), 'worker_files': sum(1 for _ in (out / 'worker').rglob('*') if _.is_file()), 'setup_files': sum(1 for _ in (out / 'setup').rglob('*') if _.is_file()), 'manifest': str(manifest), 'checksums': str(checksum_file)}, indent=2))
PY
echo "Prepared Windows publish candidate (installer compilation remains Windows-only): $OUT"
