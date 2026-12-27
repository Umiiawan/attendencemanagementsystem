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
# Refuse a legacy upgrade before stopping services or replacing application files if
# owner key provisioning has not yet been performed. Never generate a replacement here.
if ((Test-Path -LiteralPath (Join-Path $DataDir 'PostgreSQL\data\PG_VERSION')) -and
    -not (Test-Path -LiteralPath (Join-Path $DataDir 'secrets\backup-encryption.key') -PathType Leaf)) {
    throw 'Existing database requires owner recovery-key provisioning before upgrade. No application files were replaced.'
}
foreach ($dir in @($DataDir, $LogDir, (Join-Path $DataDir 'secrets'), (Join-Path $DataDir 'config'))) {
    if (-not (Test-Path -LiteralPath $dir)) { New-Item -ItemType Directory -Path $dir | Out-Null }
    # Do not revoke service access during this preflight on an existing installation.
    $item = Get-Item -LiteralPath $dir -Force
    if (-not $item.PSIsContainer -or ($item.Attributes -band [System.IO.FileAttributes]::ReparsePoint)) { throw 'Unsafe installation directory.' }
}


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
# Before Inno copies the owner verifier, secure its parent and configuration directories.
# Services are stopped now, so the installation helper can restore scoped service grants.
foreach ($dir in @($DataDir, $LogDir, (Join-Path $DataDir 'secrets'), (Join-Path $DataDir 'config'))) {
    $acl = Get-Acl -LiteralPath $dir
    $acl.SetOwner([System.Security.Principal.SecurityIdentifier]::new('S-1-5-32-544'))
    $acl.SetAccessRuleProtection($true, $false)
    foreach ($rule in @($acl.Access)) { $acl.RemoveAccessRuleSpecific($rule) }
    foreach ($sid in @('S-1-5-18','S-1-5-32-544')) {
        $identity = [System.Security.Principal.SecurityIdentifier]::new($sid)
        $acl.AddAccessRule([System.Security.AccessControl.FileSystemAccessRule]::new($identity,'FullControl','ContainerInherit, ObjectInherit','None','Allow'))
    }
    Set-Acl -LiteralPath $dir -AclObject $acl -ErrorAction Stop
}
exit 0
