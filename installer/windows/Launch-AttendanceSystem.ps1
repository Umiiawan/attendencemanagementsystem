# AAA Attendance one-click launcher. Installed with the application and used by the desktop and Start Menu shortcuts.
# It checks/starts the installer-owned Windows services, waits for bounded API health, then opens the configured local URL.
# It never starts a second API/Worker process, changes configuration, touches PostgreSQL lock files or customer data.
[CmdletBinding()]
param(
    [string]$InstallUrlFile = (Join-Path $env:ProgramData 'AttendanceSystem\install-url.txt'),
    [switch]$StartServicesOnly
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'
$script:LogPath = Join-Path (Split-Path -Parent $InstallUrlFile) 'logs\launcher.log'
$script:RequiredServices = @('AttendanceSystemPostgres', 'AttendanceSystemApi', 'AttendanceSystemWorker')

function Write-LauncherLog([string]$Message) {
    try {
        $directory = Split-Path -Parent $script:LogPath
        if (-not (Test-Path -LiteralPath $directory)) { New-Item -ItemType Directory -Force -Path $directory | Out-Null }
        Add-Content -LiteralPath $script:LogPath -Value (('[' + (Get-Date -Format 'o') + '] ' + $Message)) -Encoding ASCII
    } catch { }
}

function Show-LauncherError([string]$Message) {
    Write-LauncherLog ('ERROR: ' + $Message)
    try {
        $shell = New-Object -ComObject WScript.Shell
        [void]$shell.Popup($Message, 0, 'AAA Attendance', 16)
    } catch { Write-Error $Message }
}

function Read-AppUrl {
    if (-not (Test-Path -LiteralPath $InstallUrlFile -PathType Leaf)) {
        throw 'The installation URL file is missing. Run Repair from the AAA Attendance installer. Customer data is preserved.'
    }
    $value = (Get-Content -LiteralPath $InstallUrlFile -Raw).Trim()
    $uri = $null
    if (-not [Uri]::TryCreate($value, [UriKind]::Absolute, [ref]$uri)) {
        throw 'The installed application URL is invalid. Run Repair from the AAA Attendance installer.'
    }
    if ($uri.Scheme -ne 'http' -or @('localhost', '127.0.0.1', '::1') -notcontains $uri.Host) {
        throw 'The installed application URL is not a local address. Run Repair from the AAA Attendance installer.'
    }
    return [Uri]::new($uri.GetLeftPart([UriPartial]::Authority) + '/')
}

function Test-Elevated {
    $identity = [System.Security.Principal.WindowsIdentity]::GetCurrent()
    $principal = [System.Security.Principal.WindowsPrincipal]::new($identity)
    return $principal.IsInRole([System.Security.Principal.WindowsBuiltInRole]::Administrator)
}

function Get-AttendanceServices {
    $result = @()
    foreach ($name in $script:RequiredServices) {
        $service = Get-Service -Name $name -ErrorAction SilentlyContinue
        if ($null -eq $service) {
            throw "The required Windows service '$name' is not installed. Run Repair from the AAA Attendance installer. Customer data is preserved."
        }
        $result += $service
    }
    return $result
}

function Start-RequiredServices {
    # Start PostgreSQL first, then the API, then the Worker; each service remains installer-managed.
    $null = Get-AttendanceServices
    foreach ($name in $script:RequiredServices) {
        $service = Get-Service -Name $name -ErrorAction Stop
        if ($service.Status -ne 'Running') {
            Write-LauncherLog ("Starting service " + $name)
            try {
                Start-Service -Name $name -ErrorAction Stop
                $service.WaitForStatus('Running', [TimeSpan]::FromSeconds(60))
            } catch {
                throw ("Service '$name' could not be started. An administrator can start it from Windows Services, or run Repair from the installer. " + $_.Exception.Message)
            }
        }
    }
    Write-LauncherLog 'Required services are running.'
}

function Wait-ForHealth([Uri]$BaseUri, [int]$Seconds = 90) {
    $health = [Uri]::new($BaseUri, 'health')
    for ($attempt = 0; $attempt -lt $Seconds; $attempt++) {
        try {
            $response = Invoke-WebRequest -Uri $health.AbsoluteUri -UseBasicParsing -TimeoutSec 3 -ErrorAction Stop
            if ($response.StatusCode -eq 200) { return $true }
        } catch { }
        Start-Sleep -Seconds 1
    }
    return $false
}

try {
    $appUrl = Read-AppUrl
    if ($StartServicesOnly) {
        Start-RequiredServices
        exit 0
    }

    $needsStart = @((Get-AttendanceServices) | Where-Object { $_.Status -ne 'Running' }).Count -gt 0
    if ($needsStart -and -not (Test-Elevated)) {
        Write-LauncherLog 'Service start requires administrator approval; requesting elevation for service start only.'
        try {
            $quotedScript = '"' + $PSCommandPath.Replace('"', '\"') + '"'
            $quotedUrl = '"' + $InstallUrlFile.Replace('"', '\"') + '"'
            $arguments = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-WindowStyle', 'Hidden', '-File', $quotedScript, '-InstallUrlFile', $quotedUrl, '-StartServicesOnly')
            $elevated = Start-Process -FilePath 'powershell.exe' -Verb RunAs -ArgumentList $arguments -WindowStyle Hidden -Wait -PassThru
            if ($null -eq $elevated -or $elevated.ExitCode -ne 0) {
                throw 'Administrator approval was required to start the AAA Attendance services. Run Repair from the installer if a service is missing or cannot start.'
            }
        } catch {
            throw ('Administrator approval was cancelled or the services could not be started. Run Repair from the installer. ' + $_.Exception.Message)
        }
    } else {
        Start-RequiredServices
    }

    if (-not (Wait-ForHealth $appUrl)) {
        $listener = @()
        try { $listener = @(Get-NetTCPConnection -State Listen -LocalPort $appUrl.Port -ErrorAction Stop) } catch { }
        if ($listener.Count -gt 0) {
            $ownerProcess = ''
            try { $ownerProcess = (Get-Process -Id $listener[0].OwningProcess -ErrorAction Stop).ProcessName } catch { }
            if ($ownerProcess -match 'AttendanceSystem\.Api') {
                throw ("The AAA Attendance API is listening on port " + $appUrl.Port + " but its health check did not pass within 90 seconds. Check the AttendanceSystemApi service and logs under " + (Split-Path -Parent $script:LogPath) + ". Customer data is preserved.")
            }
            throw ("Port " + $appUrl.Port + " is already in use by another application, and AAA Attendance did not become ready. Close the other application or run Repair from the installer to select a free port. Customer data is preserved.")
        }
        throw ("The AAA Attendance API did not become ready within 90 seconds. Check the AttendanceSystemPostgres, AttendanceSystemApi and AttendanceSystemWorker services and the logs under " + (Split-Path -Parent $script:LogPath) + ". Customer data is preserved.")
    }

    Write-LauncherLog ('Opening ' + $appUrl.AbsoluteUri)
    Start-Process $appUrl.AbsoluteUri | Out-Null
    exit 0
} catch {
    if ($StartServicesOnly) {
        Write-LauncherLog ('ERROR: ' + [string]$_.Exception.Message)
        exit 1
    }
    Show-LauncherError ([string]$_.Exception.Message)
    exit 1
}
