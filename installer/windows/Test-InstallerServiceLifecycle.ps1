# Real Service Control Manager tests for the non-destructive installer service helper.
# Runs under Windows PowerShell 5.1 and PowerShell 7 on Windows. macOS must report SKIP, not PASS.
[CmdletBinding()]
param()

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

if ([System.Environment]::OSVersion.Platform -ne [System.PlatformID]::Win32NT) {
    Write-Host '[SKIP] Windows service lifecycle tests require Windows.'
    exit 0
}

$principal = New-Object System.Security.Principal.WindowsPrincipal([System.Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([System.Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw 'Windows service lifecycle tests must run as Administrator.'
}

function Write-InstallLog([string]$Message) { Write-Host ('[service-test] ' + $Message) }
$script:CreatedServices = New-Object System.Collections.Generic.List[string]
. (Join-Path $PSScriptRoot 'InstallerServices.ps1')

$name = 'AttendanceSystemLifecycleTest-' + [Guid]::NewGuid().ToString('N')
$cmd = Join-Path $env:SystemRoot 'System32\cmd.exe'
$binary = '"' + $cmd + '"'
$conflictingExpected = Join-Path $env:SystemRoot 'System32\notepad.exe'
$conflictingBinary = '"' + $conflictingExpected + '"'
$invalidDesiredName = $name + '-invalid'
$invalidDesiredBinary = '"' + $conflictingExpected + '" --target "' + $cmd + '"'
$cleanupNames = @($name, $invalidDesiredName)

try {
    $first = Ensure-AttendanceService -Name $name -BinaryPathName $binary -DisplayName 'Attendance System Lifecycle Test' `
        -ExpectedExecutable $cmd -ServiceAccount 'NT AUTHORITY\LocalService' -FallbackAccount 'LocalSystem'
    if (-not $first.Created) { throw 'Missing service registration was not created.' }
    Write-Host '[PASS] missing service registration created'

    $registration = Get-AttendanceServiceRegistration $name
    if ($null -eq $registration) { throw 'Created service is not registered.' }
    if ([string]$registration.Cim.PathName -ne $binary) { throw 'Service binary path was not recorded correctly.' }
    if ([string]$registration.Cim.StartMode -ne 'Auto') { throw 'Service startup type is not automatic.' }
    if ((Get-AttendanceServiceAccountKey ([string]$registration.Cim.StartName)) -ne 'localservice') { throw 'Service account is not LocalService.' }
    Write-Host '[PASS] created service configuration verified'

    $second = Ensure-AttendanceService -Name $name -BinaryPathName $binary -DisplayName 'Attendance System Lifecycle Test Updated' `
        -ExpectedExecutable $cmd -ServiceAccount 'NT AUTHORITY\LocalService' -FallbackAccount 'LocalSystem'
    if ($second.Created) { throw 'Existing service registration was treated as missing.' }
    $updated = Get-AttendanceServiceRegistration $name
    if ([string]$updated.Cim.DisplayName -ne 'Attendance System Lifecycle Test Updated') { throw 'Existing service was not reconfigured in place.' }
    Write-Host '[PASS] existing service reused and reconfigured idempotently'

    $conflictRejected = $false
    try {
        Ensure-AttendanceService -Name $name -BinaryPathName $conflictingBinary -DisplayName 'Attendance System Lifecycle Test' `
            -ExpectedExecutable $conflictingExpected -ServiceAccount 'NT AUTHORITY\LocalService' -FallbackAccount 'LocalSystem' | Out-Null
    } catch {
        $conflictRejected = $true
    }
    if (-not $conflictRejected) { throw 'Conflicting service registration was not rejected.' }
    if ($null -eq (Get-Service -Name $name -ErrorAction SilentlyContinue)) { throw 'Conflicting registration check deleted the existing service.' }
    if ([string](Get-AttendanceServiceRegistration $name).Cim.PathName -ne $binary) { throw 'Conflicting registration check modified the existing service.' }
    Write-Host '[PASS] conflicting service registration rejected without deletion'

    $invalidDesiredRejected = $false
    try {
        Ensure-AttendanceService -Name $invalidDesiredName -BinaryPathName $invalidDesiredBinary -DisplayName 'Attendance System Lifecycle Test Invalid' `
            -ExpectedExecutable $cmd -ServiceAccount 'NT AUTHORITY\LocalService' -FallbackAccount 'LocalSystem' | Out-Null
    } catch {
        $invalidDesiredRejected = $true
    }
    if (-not $invalidDesiredRejected) { throw 'Invalid desired executable path was not rejected.' }
    if ($null -ne (Get-Service -Name $invalidDesiredName -ErrorAction SilentlyContinue)) { throw 'Invalid desired executable path created a service.' }
    if ($script:CreatedServices.Contains($invalidDesiredName)) { throw 'Invalid desired executable path was recorded as created.' }
    Write-Host '[PASS] invalid desired executable rejected before service creation'

    $configurationFailureRejected = $false
    try {
        Ensure-AttendanceService -Name $name -BinaryPathName $binary -DisplayName 'Attendance System Lifecycle Test' `
            -ExpectedExecutable $cmd -ServiceAccount 'NT AUTHORITY\DefinitelyNotARealServiceAccount' -FallbackAccount '' | Out-Null
    } catch {
        $configurationFailureRejected = $true
    }
    if (-not $configurationFailureRejected) { throw 'Invalid service account configuration was not rejected.' }
    if ($null -eq (Get-Service -Name $name -ErrorAction SilentlyContinue)) { throw 'Configuration failure deleted the existing service.' }
    Write-Host '[PASS] service configuration failure preserved the registration'

    if (-not $script:CreatedServices.Contains($name)) { throw 'Created service was not recorded for failure-state reporting.' }
    Write-Host '[PASS] created-service baseline tracking'
    Write-Host 'PASS: installer service lifecycle tests completed.'
} finally {
    foreach ($cleanupName in $cleanupNames) {
        $service = Get-Service -Name $cleanupName -ErrorAction SilentlyContinue
        if ($null -ne $service) {
            & sc.exe delete $cleanupName | Out-Null
            if ($LASTEXITCODE -ne 0) { throw "Test service cleanup failed with sc.exe exit code $LASTEXITCODE." }
            $deadline = (Get-Date).AddSeconds(30)
            while ($null -ne (Get-Service -Name $cleanupName -ErrorAction SilentlyContinue) -and (Get-Date) -lt $deadline) { Start-Sleep -Seconds 1 }
            if ($null -ne (Get-Service -Name $cleanupName -ErrorAction SilentlyContinue)) { throw 'Test service remained registered after cleanup.' }
        }
    }
}
exit 0
