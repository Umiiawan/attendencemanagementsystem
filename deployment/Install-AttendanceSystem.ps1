[CmdletBinding(SupportsShouldProcess = $true)]
param(
    [Parameter(Mandatory = $true)] [string] $ArtifactsPath,
    [string] $InstallRoot = 'C:\AttendanceSystem',
    [string] $WorkerServiceName = 'AttendanceSystemWorker',
    [switch] $SkipMigration
)

$ErrorActionPreference = 'Stop'
$artifacts = (Resolve-Path $ArtifactsPath).Path
$apiSource = Join-Path $artifacts 'api'
$workerSource = Join-Path $artifacts 'worker'
$setupSource = Join-Path $artifacts 'setup'
foreach ($required in @($apiSource, $workerSource, $setupSource)) {
    if (-not (Test-Path -LiteralPath $required -PathType Container)) { throw "Required publish directory is missing: $required" }
}
$setupExe = Join-Path $setupSource 'AttendanceSystem.Setup.exe'
$workerExe = Join-Path $workerSource 'AttendanceSystem.Worker.exe'
if (-not (Test-Path -LiteralPath $setupExe -PathType Leaf)) { throw "Setup executable is missing: $setupExe" }
if (-not (Test-Path -LiteralPath $workerExe -PathType Leaf)) { throw "Worker executable is missing: $workerExe" }

$apiTarget = Join-Path $InstallRoot 'Api'
$workerTarget = Join-Path $InstallRoot 'Worker'
$setupTarget = Join-Path $InstallRoot 'Setup'
foreach ($target in @($apiTarget, $workerTarget, $setupTarget)) { New-Item -ItemType Directory -Path $target -Force | Out-Null }

$service = Get-Service -Name $WorkerServiceName -ErrorAction SilentlyContinue
if ($service -and $service.Status -ne 'Stopped') {
    if ($PSCmdlet.ShouldProcess($WorkerServiceName, 'Stop Windows Worker service')) {
        Stop-Service -Name $WorkerServiceName -Force
        (Get-Service -Name $WorkerServiceName).WaitForStatus('Stopped', [TimeSpan]::FromSeconds(60))
    }
}

if ($PSCmdlet.ShouldProcess($InstallRoot, 'Copy API, Worker, and Setup publish output')) {
    Copy-Item -Path (Join-Path $apiSource '*') -Destination $apiTarget -Recurse -Force
    Copy-Item -Path (Join-Path $workerSource '*') -Destination $workerTarget -Recurse -Force
    Copy-Item -Path (Join-Path $setupSource '*') -Destination $setupTarget -Recurse -Force
}

if (-not $SkipMigration) {
    if (-not $PSCmdlet.ShouldProcess('configured PostgreSQL database', 'Apply reviewed EF Core migrations')) { return }
    & (Join-Path $setupTarget 'AttendanceSystem.Setup.exe') migrate
    if ($LASTEXITCODE -ne 0) { throw "Database migration failed with exit code $LASTEXITCODE. Do not start the updated Worker." }
}

$serviceBinary = Join-Path $workerTarget 'AttendanceSystem.Worker.exe'
if (-not $service) {
    if ($PSCmdlet.ShouldProcess($WorkerServiceName, 'Install automatic Windows Worker service')) {
        New-Service -Name $WorkerServiceName -DisplayName 'Attendance System Worker' -BinaryPathName "`"$serviceBinary`"" -StartupType Automatic | Out-Null
    }
} elseif ($PSCmdlet.ShouldProcess($WorkerServiceName, 'Update Windows Worker service executable path')) {
    & sc.exe config $WorkerServiceName "binPath= `"$serviceBinary`"" start= auto | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "Could not update service configuration; sc.exe returned $LASTEXITCODE." }
}

if ($PSCmdlet.ShouldProcess($WorkerServiceName, 'Configure service failure recovery')) {
    & sc.exe failure $WorkerServiceName reset= 86400 actions= restart/60000/restart/60000/restart/60000 | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "Could not configure service recovery; sc.exe returned $LASTEXITCODE." }
    Start-Service -Name $WorkerServiceName
}
Write-Host "Deployment files installed. API files: $apiTarget. Worker service: $WorkerServiceName. Configure IIS/TLS separately and verify /health before opening access."
