# Stops existing Attendance System services before Inno Setup replaces binaries.
# Service registrations are preserved; the installation helper reuses them.
[CmdletBinding()]
param([string]$DataDir = '')

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

if ([string]::IsNullOrWhiteSpace($DataDir)) { $DataDir = Join-Path $env:ProgramData 'AttendanceSystem' }
$DataDir = [System.IO.Path]::GetFullPath($DataDir)
$LogDir = Join-Path $DataDir 'logs'
$logPath = Join-Path $LogDir ('prepare-' + (Get-Date -Format 'yyyyMMdd-HHmmss') + '.log')
try { New-Item -ItemType Directory -Force -Path $LogDir | Out-Null } catch { }

function Write-PrepareLog([string]$Message) {
    $line = '[' + (Get-Date -Format 'o') + '] ' + $Message
    if (Test-Path -LiteralPath $LogDir) {
        Add-Content -LiteralPath $logPath -Value $line -Encoding ASCII -ErrorAction SilentlyContinue
    }
    Write-Host $line
}

$serviceNames = @('AttendanceSystemApi', 'AttendanceSystemWorker', 'AttendanceSystemPostgres')
$baseline = @()
foreach ($name in $serviceNames) {
    $service = Get-Service -Name $name -ErrorAction SilentlyContinue
    if ($null -eq $service) {
        $baseline += [pscustomobject]@{ name = $name; exists = $false; status = 'Absent'; startType = '' }
    } else {
        $baseline += [pscustomobject]@{ name = $name; exists = $true; status = [string]$service.Status; startType = [string]$service.StartType }
    }
}
try {
    $payload = [pscustomobject]@{
        schemaVersion = 1
        createdAtUtc = (Get-Date).ToUniversalTime().ToString('o')
        services = $baseline
    }
    [System.IO.File]::WriteAllText((Join-Path $LogDir 'service-baseline.log'), ($payload | ConvertTo-Json -Depth 5), [System.Text.UTF8Encoding]::new($false))
    Write-PrepareLog 'Saved pre-install service baseline.'
} catch {
    Write-PrepareLog ('Could not save pre-install service baseline: ' + $_.Exception.Message)
}

foreach ($name in $serviceNames) {
    try {
        $service = Get-Service -Name $name -ErrorAction SilentlyContinue
        if ($null -eq $service) {
            Write-PrepareLog "$name is absent; nothing to stop."
            continue
        }
        if ($service.Status -eq 'Stopped') {
            Write-PrepareLog "$name is already stopped."
            continue
        }
        Write-PrepareLog "Stopping $name."
        Stop-Service -Name $name -Force -ErrorAction Stop
        $service.WaitForStatus('Stopped', [TimeSpan]::FromSeconds(90))
        $service.Refresh()
        if ($service.Status -ne 'Stopped') { throw "status is $($service.Status)" }
        Write-PrepareLog "$name stopped."
    } catch {
        Write-PrepareLog ("Could not stop ${name}: " + $_.Exception.Message)
        throw "Service $name could not be stopped. See $logPath. Restart Windows and retry; customer data was not changed."
    }
}
exit 0
