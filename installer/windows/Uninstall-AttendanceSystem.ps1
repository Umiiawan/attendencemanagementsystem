# Attendance System uninstall helper.
# Stops and removes services, but intentionally preserves C:\ProgramData\AttendanceSystem (database, subscription,
# protected secrets, configuration, logs and backups). Removing customer data is a separate, explicit operation.
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string]$DataDir
)

$ErrorActionPreference = 'SilentlyContinue'
$DataDir = [System.IO.Path]::GetFullPath($DataDir)
$LogDir = Join-Path $DataDir 'logs'
New-Item -ItemType Directory -Force -Path $LogDir | Out-Null
$LogPath = Join-Path $LogDir ('uninstall-' + (Get-Date -Format 'yyyyMMdd-HHmmss') + '.log')

function Write-UninstallLog([string]$Message) {
    Add-Content -Path $LogPath -Value ('[' + (Get-Date -Format 's') + '] ' + $Message) -Encoding ASCII
}

Write-UninstallLog 'Attendance System uninstall started'
Write-UninstallLog 'Customer data, subscription, database, secrets, logs and backups are preserved by default.'

foreach ($name in @('AttendanceSystemApi', 'AttendanceSystemWorker', 'AttendanceSystemPostgres')) {
    $service = Get-Service -Name $name -ErrorAction SilentlyContinue
    if ($null -ne $service) {
        Write-UninstallLog "Stopping service $name"
        Stop-Service -Name $name -Force -ErrorAction SilentlyContinue
        Start-Sleep -Seconds 2
        & sc.exe delete $name | Out-Null
        Write-UninstallLog "Deleted service $name"
    }
}

# Remove only the firewall rules created by this installer; leave all other rules untouched.
Get-NetFirewallRule -ErrorAction SilentlyContinue |
    Where-Object { $_.DisplayName -like 'Attendance System API*' } |
    ForEach-Object {
        Write-UninstallLog ("Removing firewall rule " + $_.DisplayName)
        Remove-NetFirewallRule -Name $_.Name -ErrorAction SilentlyContinue
    }

Write-UninstallLog 'Uninstall helper finished. ProgramData content was not deleted.'
exit 0
