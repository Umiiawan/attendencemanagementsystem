# Collect verbatim packaged notices for resolved .NET and frontend runtime dependencies.
# An empty notice set is recorded, not treated as a legal clearance.
[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)][string]$PublishRoot,
    [Parameter(Mandatory=$true)][string]$FrontendRoot,
    [Parameter(Mandatory=$true)][string]$Destination
)
$ErrorActionPreference = 'Stop'
$nugetRoot = if ($env:NUGET_PACKAGES) { $env:NUGET_PACKAGES } else { Join-Path $HOME '.nuget/packages' }
if (Test-Path -LiteralPath $Destination) { throw 'Notice destination already exists; use a fresh publish directory.' }
New-Item -ItemType Directory -Path $Destination | Out-Null
$records = [ordered]@{}
function Add-Notices([string]$Id, [string]$Path) {
    if ($records.Contains($Id)) { return }
    $files = @()
    if (Test-Path -LiteralPath $Path -PathType Container) {
        $files = @(Get-ChildItem -LiteralPath $Path -File | Where-Object {
            $_.Name -match '^(license|licence|copying|notice|third[-_ ]?party[-_ ]?notices|thirdpartynotices|copyright)([._ -].*)?$'
        } | Sort-Object Name)
    }
    $safeId = $Id -replace '[^A-Za-z0-9_.-]', '_'
    if ($files.Count -gt 0) {
        $folder = Join-Path $Destination $safeId
        New-Item -ItemType Directory -Path $folder | Out-Null
        foreach ($file in $files) { Copy-Item -LiteralPath $file.FullName -Destination $folder }
    }
    $records[$Id] = @($files | ForEach-Object { $_.Name })
}
foreach ($depsFile in @(Get-ChildItem -LiteralPath $PublishRoot -Recurse -File -Filter '*.deps.json')) {
    $deps = Get-Content -LiteralPath $depsFile.FullName -Raw | ConvertFrom-Json
    foreach ($lib in $deps.libraries.PSObject.Properties) {
        if ($lib.Value.type -eq 'package' -and $lib.Value.path -match '^[A-Za-z0-9_.-]+/[A-Za-z0-9_.+-]+$') {
            Add-Notices ('nuget-' + $lib.Name) (Join-Path $nugetRoot $lib.Value.path)
        }
    }
}
# Preserve the actual runtime distribution notices in the published components.
foreach ($component in @('api','worker','setup')) {
    Add-Notices ("runtime-" + $component) (Join-Path $PublishRoot $component)
}
# Node is already a build prerequisite. Emit an array so Windows PowerShell 5.1
# does not reject package-lock's empty root property.
$npmJson = & node -e 'const x=JSON.parse(require("fs").readFileSync(process.argv[1],"utf8")); console.log(JSON.stringify(Object.entries(x.packages).filter(([p,v])=>p&&!v.dev).map(([p,v])=>({path:p,version:v.version}))))' (Join-Path $FrontendRoot 'package-lock.json')
if ($LASTEXITCODE -ne 0) { throw 'Unable to read frontend dependency lock.' }
foreach ($entry in @($npmJson | ConvertFrom-Json)) {
    if ($entry.path -notmatch '^node_modules/(?:[A-Za-z0-9_.@-]+/)*[A-Za-z0-9_.@-]+$') { continue }
    Add-Notices ('npm-' + $entry.path + '@' + $entry.version) (Join-Path $FrontendRoot $entry.path)
}
$records | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $Destination 'notice-inventory.json') -Encoding UTF8
$missing = @($records.Keys | Where-Object { $records[$_].Count -eq 0 })
Write-Host "Collected dependency notices: $($records.Count - $missing.Count)/$($records.Count); unresolved notice entries: $($missing.Count). See notice-inventory.json; distribution clearance remains manual."
