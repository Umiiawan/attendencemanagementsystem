# Attendance System uninstall helper.
# Stops and removes services and only this installer's firewall rule. Customer data, database, activation,
# protected secrets, configuration, logs and backups under ProgramData are intentionally preserved.
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string]$DataDir
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'
$DataDir = [System.IO.Path]::GetFullPath($DataDir)
$LogDir = Join-Path $DataDir 'logs'
New-Item -ItemType Directory -Force -Path $LogDir | Out-Null
$LogPath = Join-Path $LogDir ('uninstall-' + (Get-Date -Format 'yyyyMMdd-HHmmss') + '.log')
$script:Failed = $false

function Write-UninstallLog([string]$Message) {
    Add-Content -Path $LogPath -Value ('[' + (Get-Date -Format 'o') + '] ' + $Message) -Encoding ASCII
}

function Stop-And-Remove([string]$Name) {
    $service = Get-Service -Name $Name -ErrorAction SilentlyContinue
    if ($null -eq $service) { return }
    Write-UninstallLog "Stopping service $Name"
    try {
        if ($service.Status -ne 'Stopped') {
            Stop-Service -Name $Name -Force -ErrorAction Stop
            $service.WaitForStatus('Stopped', [TimeSpan]::FromSeconds(90))
        }
        & sc.exe delete $Name | Out-Null
        if ($LASTEXITCODE -ne 0) { throw "sc.exe delete returned $LASTEXITCODE" }
        $deadline = (Get-Date).AddSeconds(30)
        while ($null -ne (Get-Service -Name $Name -ErrorAction SilentlyContinue) -and (Get-Date) -lt $deadline) { Start-Sleep -Seconds 1 }
        if ($null -ne (Get-Service -Name $Name -ErrorAction SilentlyContinue)) { throw "service is still registered" }
        Write-UninstallLog "Deleted service $Name"
    } catch {
        $script:Failed = $true
        Write-UninstallLog "Could not remove service ${Name}: $($_.Exception.Message)"
    }
}

Write-UninstallLog 'Attendance System uninstall started'
Write-UninstallLog 'Customer data, subscription, database, secrets, logs and backups are preserved by default.'
foreach ($name in @('AttendanceSystemApi', 'AttendanceSystemWorker', 'AttendanceSystemPostgres')) { Stop-And-Remove $name }

try {
    Get-NetFirewallRule -ErrorAction SilentlyContinue |
        Where-Object { $_.DisplayName -like 'Attendance System API*' } |
        ForEach-Object {
            Write-UninstallLog ("Removing firewall rule " + $_.DisplayName)
            Remove-NetFirewallRule -Name $_.Name -ErrorAction SilentlyContinue
        }
} catch {
    $script:Failed = $true
    Write-UninstallLog "Firewall cleanup failed: $($_.Exception.Message)"
}

if ($script:Failed) {
    Write-UninstallLog 'Uninstall finished with service cleanup errors. ProgramData was not deleted.'
    exit 1
}
Write-UninstallLog 'Uninstall helper finished. ProgramData content was not deleted.'
exit 0
