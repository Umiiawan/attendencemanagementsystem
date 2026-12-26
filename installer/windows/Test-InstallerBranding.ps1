# Static H11.7D validation for the branded installer. Runs without installing or modifying anything.
[CmdletBinding()]
param()

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
function Read-Text([string]$Relative) { Get-Content -LiteralPath (Join-Path $root $Relative) -Raw }
function Assert-Match([string]$Text, [string]$Pattern, [string]$Label) {
    if ($Text -notmatch $Pattern) { throw "Installer branding validation failed: $Label" }
}

$package = (Read-Text 'frontend\package.json') | ConvertFrom-Json
if ([string]$package.version -notmatch '^\d+\.\d+\.\d+$') { throw 'Central frontend version metadata is invalid.' }
$iss = Read-Text 'installer\AttendanceSystem.iss'
$launcher = Read-Text 'installer\windows\Launch-AttendanceSystem.ps1'
$installerHelper = Read-Text 'installer\windows\Install-AttendanceSystem.ps1'
$buildScript = Read-Text 'installer\build-installer.ps1'

Assert-Match $iss 'AppId=\{\{9C1F0B44-6D2A-4D77-9F4B-2F0C1A6E8D31\}' 'AppId was changed'
Assert-Match $iss '#define AppName "AAA Attendance Management System"' 'product name'
Assert-Match $iss '#define AppShortName "AAA Attendance"' 'shortcut name'
Assert-Match $iss '#define AppPublisher "Attendance System"' 'publisher identity'
Assert-Match $iss '#define ClientBrand "AAA Safety & Security"' 'client brand'
Assert-Match $iss 'AppVerName=\{#AppShortName\} Setup' 'installer display title'
Assert-Match $iss 'SetupIconFile=\.\.\\installer\\branding\\aaa-logo\.ico' 'installer icon'
Assert-Match $iss 'WizardSmallImageFile=\.\.\\installer\\branding\\aaa-logo-256\.png' 'wizard branding'
Assert-Match $iss 'UninstallDisplayIcon=\{app\}\\Branding\\aaa-logo\.ico' 'applications-list icon'
Assert-Match $iss 'Name: "\{autodesktop\}\\{#AppShortName\}"' 'desktop shortcut'
Assert-Match $iss 'WorkingDir: "\{app\}"' 'shortcut working directory'
Assert-Match $iss 'Launch-AttendanceSystem\.ps1' 'shortcut launcher target'
Assert-Match $iss 'install-url\.txt' 'configured local URL argument'
Assert-Match $iss '\[Run\][\s\S]*Flags: postinstall nowait skipifsilent unchecked' 'optional launch after installation'
if ($iss -match 'Name: "\{autodesktop\}[^"]*"; Filename: "\{app\}\\AttendanceSystem\.url"') { throw 'Legacy .url desktop shortcut remains.' }
if ($iss -match 'Tasks: desktopicon') { throw 'Removed optional desktop task is still referenced.' }
if ($iss -match 'Type: filesandordirs; Name: "\{commonappdata\}\\AttendanceSystem"') { throw 'Uninstall must not delete the customer data directory.' }

Assert-Match $buildScript 'packageMetadata\.version' 'central version lookup'
Assert-Match $buildScript '/DAppVersion=' 'version passed to Inno Setup'
Assert-Match $installerHelper '\[string\]\$AppVersion' 'installer helper version parameter'
if ($installerHelper -match "installerVersion = '1\.2\.0'") { throw 'Installer helper still hardcodes the release version.' }
Assert-Match $installerHelper 'pre-upgrade-backup' 'pre-upgrade backup preservation'

foreach ($service in @('AttendanceSystemPostgres', 'AttendanceSystemApi', 'AttendanceSystemWorker')) {
    Assert-Match $launcher $service ('launcher service check: ' + $service)
}
Assert-Match $launcher 'install-url\.txt' 'launcher configured URL'
Assert-Match $launcher 'Wait-ForHealth' 'bounded health wait'
Assert-Match $launcher 'Start-Service' 'service startup'
Assert-Match $launcher 'is already in use by another application' 'occupied-port message'
Assert-Match $launcher 'Verb RunAs' 'elevation for service startup only'
if ($launcher -match ':5000\b') { throw 'Launcher hardcodes the macOS development port.' }
if ($launcher -match 'postmaster\.pid|Remove-Item|Stop-Service') { throw 'Launcher contains an unexpected destructive or database action.' }

$iconPath = Join-Path $root 'installer\branding\aaa-logo.ico'
if (-not (Test-Path -LiteralPath $iconPath -PathType Leaf)) { throw 'Installer ICO is missing.' }
$icon = [System.IO.File]::ReadAllBytes($iconPath)
if ([BitConverter]::ToUInt16($icon, 2) -ne 1) { throw 'Branding asset is not a Windows ICO.' }
$count = [int][BitConverter]::ToUInt16($icon, 4)
$sizes = @()
for ($i = 0; $i -lt $count; $i++) {
    $offset = 6 + ($i * 16)
    $width = [int]$icon[$offset]
    $height = [int]$icon[$offset + 1]
    if ($width -eq 0) { $width = 256 }
    if ($height -eq 0) { $height = 256 }
    if ($width -ne $height) { throw 'ICO contains a non-square resolution.' }
    $sizes += $width
}
foreach ($required in @(16, 24, 32, 48, 64, 128, 256)) {
    if ($sizes -notcontains $required) { throw "ICO is missing the ${required}x${required} resolution." }
}

Write-Host "Installer branding validation: PASS (version $($package.version); ICO sizes: $($sizes -join ', '))"
