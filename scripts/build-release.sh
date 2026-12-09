#!/bin/bash
# Reproducible release packaging. Run from the repository root.
# Windows installer compilation is intentionally NOT attempted on macOS; use installer/build-installer.ps1.
set -euo pipefail
cd "$(dirname "$0")/.."
ROOT="$(pwd)"
export DOTNET_ROOT="${DOTNET_ROOT:-/tmp/dotnet-sdk}"; export PATH="$DOTNET_ROOT:$PATH"
RELEASE="$ROOT/release"
rm -rf "$RELEASE/development" "$RELEASE/vendor-private" "$RELEASE/customer"
mkdir -p "$RELEASE"/{customer,vendor-private/LicenseTool,development}

echo "Building backend (Release)…"
dotnet publish src/AttendanceSystem.Api/AttendanceSystem.Api.csproj -c Release -o "$RELEASE/development/publish/api"
dotnet publish src/AttendanceSystem.Worker/AttendanceSystem.Worker.csproj -c Release -o "$RELEASE/development/publish/worker"
dotnet publish tools/AttendanceSystem.Setup/AttendanceSystem.Setup.csproj -c Release -o "$RELEASE/development/publish/setup"
dotnet publish tools/AttendanceSystem.VendorTool/AttendanceSystem.VendorTool.csproj -c Release -o "$RELEASE/vendor-private/LicenseTool"

echo "Building frontend…"
(cd frontend && npm run build)
mkdir -p "$RELEASE/development/publish/api/wwwroot"
cp -R frontend/dist/. "$RELEASE/development/publish/api/wwwroot/"

cp docs/installation-guide.md docs/offline-deployment.md docs/backup-restore.md docs/quick-start.md docs/hardware-compatibility.md \
   docs/security-review.md "$RELEASE/customer/" 2>/dev/null || true
cp docs/release-notes.txt "$RELEASE/customer/" 2>/dev/null || true
cp scripts/run-macos.command "$RELEASE/development/"
cp docs/development-guide.md "$RELEASE/development/" 2>/dev/null || true
cp vendor/License-Generation-Guide.md "$RELEASE/vendor-private/" 2>/dev/null || true

(cd "$RELEASE" && find . -type f ! -name SHA256SUMS.txt -print0 | xargs -0 shasum -a 256 > SHA256SUMS.txt)
echo "Release tree: $RELEASE"
echo "NOTE: AttendanceSystem-Setup-x64.exe is produced only on Windows via installer/build-installer.ps1."
