# Attendance System offline Windows installer helper.
# Runs elevated from Inno Setup. It never accepts secrets on the command line and never logs passwords, JWT keys,
# owner hashes or connection strings. Every stage is resumable; existing customer data is never recreated.
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string]$AppDir,
    [Parameter(Mandatory = $true)][string]$DataDir,
    [Parameter(Mandatory = $true)][string]$PostgresZip,
    [Parameter(Mandatory = $true)][string]$VcRedist,
    [int]$PostgresPort = 0,
    [int]$ApiPort = 0,
    [switch]$OpenFirewall,
    [switch]$LaunchBrowser,
    [string]$AppVersion = ''
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$script:Stage = 'startup'
$script:Secrets = New-Object System.Collections.Generic.List[string]
$script:State = @{}
$script:CreatedServices = New-Object System.Collections.Generic.List[string]
$script:ServiceBaseline = @()
$script:ServiceBaselineSource = 'none'
$script:ExistingInstallation = $false
$script:MigrationsStarted = $false
$script:MigrationsCompleted = $false
$script:ConfigurationWritten = $false
$preUpgradeDumpPath = $null
$preUpgradeManifestPath = $null

$AppDir = [System.IO.Path]::GetFullPath($AppDir)
$DataDir = [System.IO.Path]::GetFullPath($DataDir)
$SecretsDir = Join-Path $DataDir 'secrets'
$ConfigDir = Join-Path $DataDir 'config'
$LogsDir = Join-Path $DataDir 'logs'
$BackupsDir = Join-Path $DataDir 'backups'
$PhotoDir = Join-Path $DataDir 'employee_photos'
$SnapshotDir = Join-Path $DataDir 'attendance_snapshots'
$PgRoot = Join-Path $AppDir 'PostgreSQL'
$PgHome = Join-Path $PgRoot 'pgsql'
$PgBin = Join-Path $PgHome 'bin'
$PgData = Join-Path $DataDir 'PostgreSQL\data'
$ApiDir = Join-Path $AppDir 'Api'
$WorkerDir = Join-Path $AppDir 'Worker'
$SetupDir = Join-Path $AppDir 'Setup'
$ConfigPath = Join-Path $ConfigDir 'appsettings.Production.json'
$ApiConfigPath = Join-Path $ApiDir 'appsettings.Production.json'
$ApiTemplatePath = Join-Path $ApiDir 'appsettings.Production.template.json'
$WorkerConfigPath = Join-Path $WorkerDir 'appsettings.Production.json'
$StatePath = Join-Path $ConfigDir 'install-state.json'
$ConnectionSecretPath = Join-Path $SecretsDir 'database-password.txt'
$JwtSecretPath = Join-Path $SecretsDir 'jwt.key'
$SuperuserPath = Join-Path $SecretsDir 'postgres-superuser.txt'
$OwnerHashPath = Join-Path $SecretsDir 'owner-credential.hash'
$DeviceKeyPath = Join-Path $SecretsDir 'device-credentials.key'
$RecoveryKeyPath = Join-Path $SecretsDir 'backup-encryption.key'
$IntegrityDir = Join-Path $SecretsDir 'license-integrity'
$IntegrityKeyPath = Join-Path $IntegrityDir 'integrity.key'
$IntegrityStatePath = Join-Path $IntegrityDir 'integrity.seal'
$InstallLog = Join-Path $LogsDir ('install-' + (Get-Date -Format 'yyyyMMdd-HHmmss') + '.log')
$ServiceBaselinePath = Join-Path $LogsDir 'service-baseline.log'
$script:LogReady = $false
$env:Backup__EncryptionKeyPath = $RecoveryKeyPath
if ([string]::IsNullOrWhiteSpace($AppVersion)) { throw 'AppVersion is required. The AAA Attendance installer passes its build version to this helper.' }
$script:RebootRecommended = $false

foreach ($dir in @($DataDir, $SecretsDir, $ConfigDir, $LogsDir, $BackupsDir, $PhotoDir, $SnapshotDir, (Join-Path $DataDir 'PostgreSQL'))) {
    if (-not (Test-Path -LiteralPath $dir)) { New-Item -ItemType Directory -Path $dir | Out-Null }
    $item = Get-Item -LiteralPath $dir -Force
    if (-not $item.PSIsContainer -or ($item.Attributes -band [System.IO.FileAttributes]::ReparsePoint)) { throw 'Unsafe installer-managed directory.' }
}

function Protect-LogText([string]$Text) {
    foreach ($secret in $script:Secrets.ToArray()) {
        if (-not [string]::IsNullOrEmpty($secret) -and $secret.Length -ge 8) { $Text = $Text.Replace($secret, '***') }
    }
    $Text = [regex]::Replace($Text, '(?im)\b(password|pwd|jwt[_-]?key|owner[_-]?credential|credential|secret)\s*[=:]\s*[^\s;]+', '$1=***')
    $Text = [regex]::Replace($Text, '\$2[aby]\$[0-9]{2}\$[./A-Za-z0-9]{53}', '***')
    return $Text
}

function Write-InstallLog([string]$Message) {
    $line = '[' + (Get-Date -Format 'o') + '] [' + $script:Stage + '] ' + (Protect-LogText $Message)
    Add-Content -Path $InstallLog -Value $line -Encoding ASCII
    Write-Host $line
}

function Add-Secret([string]$Value) {
    if (-not [string]::IsNullOrEmpty($Value) -and -not $script:Secrets.Contains($Value)) { $script:Secrets.Add($Value) }
}

function New-RandomSecret([int]$Bytes) {
    $buffer = New-Object byte[] $Bytes
    $rng = [System.Security.Cryptography.RandomNumberGenerator]::Create()
    try { $rng.GetBytes($buffer) } finally { $rng.Dispose() }
    return ([Convert]::ToBase64String($buffer)).Replace('+', '-').Replace('/', '_').TrimEnd('=')
}


function Grant-Sid([string]$Path, [bool]$IsDirectory, [string]$Sid, [string]$Rights) {
    if (-not (Test-Path -LiteralPath $Path)) { return }
    $suffix = if ($IsDirectory) { '(OI)(CI)' } else { '' }
    $permission = '*' + $Sid + ':' + $suffix + $Rights
    $aclOutput = & icacls.exe $Path /grant:r $permission 2>&1
    $aclExitCode = $LASTEXITCODE
    if ($aclExitCode -ne 0) {
        Write-InstallLog ("icacls exit code: " + $aclExitCode)
        Write-InstallLog ($aclOutput | Out-String)
        throw "Could not grant $Rights to $Sid on $Path."
    }
}

function Write-ProtectedText([string]$Path, [string]$Text) {
    if (Test-Path -LiteralPath $Path) { Protect-Path $Path $false }
    [System.IO.File]::WriteAllText($Path, $Text, [System.Text.UTF8Encoding]::new($false))
    Protect-Path $Path $false
}

function Read-JsonFile([string]$Path, [string]$Label) {
    try {
        $raw = Get-Content -LiteralPath $Path -Raw -ErrorAction Stop
        if ([string]::IsNullOrWhiteSpace($raw)) { throw 'file is empty' }
        $value = $raw | ConvertFrom-Json -ErrorAction Stop
        if ($null -eq $value) { throw 'file contains null JSON' }
        return $value
    } catch {
        throw "$Label is unreadable at $Path. Do not delete it. Restore it from a backup or contact support. $($_.Exception.Message)"
    }
}

function Merge-Json($Base, $Overlay) {
    if ($null -eq $Overlay) { return }
    foreach ($property in $Overlay.PSObject.Properties) {
        $existing = $Base.PSObject.Properties[$property.Name]
        if ($null -ne $existing -and $existing.Value -is [pscustomobject] -and $property.Value -is [pscustomobject]) {
            Merge-Json $existing.Value $property.Value
        } else {
            $Base | Add-Member -MemberType NoteProperty -Name $property.Name -Value $property.Value -Force
        }
    }
}

function Set-JsonProperty($Object, [string]$Name, $Value) {
    if ($null -eq $Object.PSObject.Properties[$Name]) {
        $Object | Add-Member -MemberType NoteProperty -Name $Name -Value $Value -Force
    } else {
        $Object.$Name = $Value
    }
}

function Test-AttendanceRecoverableConfiguration($Configuration) {
    if ($null -eq $Configuration) { return $false }
    if ($null -eq $Configuration.PSObject.Properties['ConnectionStrings'] -or $null -eq $Configuration.ConnectionStrings) { return $false }
    if ($null -eq $Configuration.ConnectionStrings.PSObject.Properties['Default']) { return $false }
    $connectionString = [string]$Configuration.ConnectionStrings.Default
    if ([string]::IsNullOrWhiteSpace($connectionString)) { return $false }
    try {
        $builder = New-Object System.Data.Common.DbConnectionStringBuilder
        $builder.set_ConnectionString($connectionString)
        foreach ($key in @('Port', 'Database', 'Username', 'Password')) {
            if ([string]::IsNullOrWhiteSpace([string]$builder[$key])) { return $false }
        }
    } catch {
        return $false
    }
    if ($null -eq $Configuration.PSObject.Properties['Jwt'] -or $null -eq $Configuration.Jwt) { return $false }
    if ($null -eq $Configuration.Jwt.PSObject.Properties['Key']) { return $false }
    if ([string]::IsNullOrWhiteSpace([string]$Configuration.Jwt.Key) -or ([string]$Configuration.Jwt.Key).Length -lt 32) { return $false }
    return $true
}

function Save-State {
    if ($null -eq $script:State -or $script:State.Count -eq 0) { return }
    $script:State['updatedAt'] = (Get-Date).ToString('o')
    Write-ProtectedText $StatePath ($script:State | ConvertTo-Json -Depth 8)
}

function Set-Stage([string]$Name) { $script:Stage = $Name; Write-InstallLog "Stage started: $Name"; Save-State }
function Complete-Stage([string]$Name) { $script:State[$Name] = 'complete'; Save-State; Write-InstallLog "Stage complete: $Name" }

function Invoke-Captured([string]$Stage, [string]$FilePath, [string[]]$Arguments, [int[]]$AllowedExitCodes = @(0)) {
    $safe = ($Stage -replace '[^A-Za-z0-9_.-]', '-')
    $outPath = Join-Path $LogsDir ($safe + '.out.log')
    $errPath = Join-Path $LogsDir ($safe + '.err.log')
    $errTemp = Join-Path $env:TEMP ('attendance-stderr-' + [Guid]::NewGuid().ToString('N') + '.txt')
    $text = ''
    $errText = ''
    $code = -1
    try {
        $output = & $FilePath @Arguments 2> $errTemp
        $code = [int]$LASTEXITCODE
        $text = Protect-LogText (($output | Out-String).Trim())
        if (Test-Path $errTemp) { $errText = Protect-LogText ([string](Get-Content -LiteralPath $errTemp -Raw -ErrorAction SilentlyContinue)) }
    } finally { Remove-Item -LiteralPath $errTemp -Force -ErrorAction SilentlyContinue }
    [System.IO.File]::WriteAllText($outPath, $text, [System.Text.UTF8Encoding]::new($false))
    [System.IO.File]::WriteAllText($errPath, $errText, [System.Text.UTF8Encoding]::new($false))
    Write-InstallLog "$Stage exit code $code"
    if ($AllowedExitCodes -notcontains $code) {
        throw "$Stage failed with exit code $code. See $outPath and the diagnostic bundle."
    }
    return [pscustomobject]@{ ExitCode = $code; Output = $text }
}

function Invoke-Process([string]$Stage, [string]$FilePath, [string]$Arguments, [int[]]$AllowedExitCodes = @(0)) {
    $safe = ($Stage -replace '[^A-Za-z0-9_.-]', '-')
    $outPath = Join-Path $LogsDir ($safe + '.out.log')
    $errPath = Join-Path $LogsDir ($safe + '.err.log')
    $process = Start-Process -FilePath $FilePath -ArgumentList $Arguments -NoNewWindow -Wait -PassThru `
        -RedirectStandardOutput $outPath -RedirectStandardError $errPath
    $code = [int]$process.ExitCode
    foreach ($path in @($outPath, $errPath)) {
        if (Test-Path $path) {
            $raw = [string](Get-Content -LiteralPath $path -Raw -ErrorAction SilentlyContinue)
            [System.IO.File]::WriteAllText($path, (Protect-LogText $raw), [System.Text.UTF8Encoding]::new($false))
        }
    }
    Write-InstallLog "$Stage exit code $code"
    if ($AllowedExitCodes -notcontains $code) {
        throw "$Stage failed with exit code $code. See $outPath and $errPath."
    }
    return [pscustomobject]@{ ExitCode = $code; OutputPath = $outPath; ErrorPath = $errPath }
}

function Invoke-PsqlQuery([string]$Database, [string]$Sql, [string]$Stage, [string]$Password, [string]$User = 'postgres') {
    $psql = Join-Path $PgBin 'psql.exe'
    if (-not (Test-Path $psql)) { throw "psql.exe is missing: $psql" }
    if ([string]::IsNullOrEmpty($Password)) { throw 'Database password is unavailable for psql.' }
    Add-Secret $Password
    $old = $env:PGPASSWORD
    $env:PGPASSWORD = $Password
    try {
        $safe = ($Stage -replace '[^A-Za-z0-9_.-]', '-')
        $outPath = Join-Path $LogsDir ($safe + '.out.log')
        $errPath = Join-Path $LogsDir ($safe + '.err.log')
        $errTemp = Join-Path $env:TEMP ('attendance-query-' + [Guid]::NewGuid().ToString('N') + '.txt')

        try {
            $output = $Sql | & $psql -h 127.0.0.1 -p $PostgresPort -U $User -d $Database -X -A -t -v ON_ERROR_STOP=1 -f - 2> $errTemp
            $code = [int]$LASTEXITCODE
            $text = Protect-LogText (($output | Out-String).Trim())
            $errText = ''
            if (Test-Path $errTemp) {
                $errText = Protect-LogText ([string](Get-Content -LiteralPath $errTemp -Raw -ErrorAction SilentlyContinue))
            }
            [System.IO.File]::WriteAllText($outPath, $text, [System.Text.UTF8Encoding]::new($false))
            [System.IO.File]::WriteAllText($errPath, $errText, [System.Text.UTF8Encoding]::new($false))
            Write-InstallLog "$Stage exit code $code"
            if ($code -ne 0) {
                throw "$Stage failed with exit code $code. See $outPath and $errPath."
            }
        } finally {
            Remove-Item -LiteralPath $errTemp -Force -ErrorAction SilentlyContinue
        }

        $lines = @($text -split "`r?`n" | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
        if ($lines.Count -eq 0) { return '' }
        return [string]$lines[$lines.Count - 1]
    } finally {
        if ($null -eq $old) { Remove-Item Env:PGPASSWORD -ErrorAction SilentlyContinue } else { $env:PGPASSWORD = $old }
    }
}

function Invoke-PsqlInput([string]$Database, [string]$Sql, [string]$Stage, [string]$Password, [string]$User = 'postgres') {
    $psql = Join-Path $PgBin 'psql.exe'
    if ([string]::IsNullOrEmpty($Password)) { throw 'Database password is unavailable for psql.' }
    Add-Secret $Password
    $old = $env:PGPASSWORD
    $env:PGPASSWORD = $Password
    try {
        $output = $Sql | & $psql -h 127.0.0.1 -p $PostgresPort -U $User -d $Database -v ON_ERROR_STOP=1 2>&1
        $code = [int]$LASTEXITCODE
        $safePath = Join-Path $LogsDir (($Stage -replace '[^A-Za-z0-9_.-]', '-') + '.out.log')
        [System.IO.File]::WriteAllText($safePath, (Protect-LogText (($output | Out-String).Trim())), [System.Text.UTF8Encoding]::new($false))
        Write-InstallLog "$Stage exit code $code"
        if ($code -ne 0) { throw "$Stage failed with exit code $code. See $safePath." }
    } finally {
        if ($null -eq $old) { Remove-Item Env:PGPASSWORD -ErrorAction SilentlyContinue } else { $env:PGPASSWORD = $old }
    }
}

function Get-FreeSpaceMB([string]$Path) {
    $full = [System.IO.Path]::GetFullPath($Path)
    if ($full.StartsWith('\\')) { throw 'Install and data paths must be on a local fixed disk, not a UNC share.' }
    $root = [System.IO.Path]::GetPathRoot($full)
    $drive = Get-CimInstance Win32_LogicalDisk -Filter ("DeviceID='" + $root.TrimEnd('\') + "'") -ErrorAction SilentlyContinue
    if ($null -ne $drive -and $null -ne $drive.FreeSpace) { return [math]::Round([double]$drive.FreeSpace / 1MB) }
    $letter = $root.TrimEnd('\').TrimEnd(':')
    $psDrive = Get-PSDrive -Name $letter -ErrorAction SilentlyContinue
    if ($null -ne $psDrive) { return [math]::Round([double]$psDrive.Free / 1MB) }
    throw "Could not determine free disk space for $Path."
}

function Test-PendingReboot {
    $keys = @(
        'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending',
        'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired'
    )
    foreach ($key in $keys) { if (Test-Path $key) { return $true } }
    $pending = Get-ItemProperty -Path 'HKLM:\SYSTEM\CurrentControlSet\Control\Session Manager' -Name PendingFileRenameOperations -ErrorAction SilentlyContinue
    return ($null -ne $pending)
}

function Test-PortInUse([int]$Port) {
    if ($Port -le 0 -or $Port -gt 65535) { return $true }
    $listeners = [System.Net.NetworkInformation.IPGlobalProperties]::GetIPGlobalProperties().GetActiveTcpListeners()
    if (@($listeners | Where-Object { $_.Port -eq $Port }).Count -gt 0) { return $true }
    $listener = $null
    try {
        $listener = [System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Any, $Port)
        $listener.Start()
        return $false
    } catch { return $true }
    finally { if ($null -ne $listener) { try { $listener.Stop() } catch { } } }
}

function Find-FreePort([int]$Start, [int]$End) {
    for ($port = $Start; $port -le $End; $port++) { if (-not (Test-PortInUse $port)) { return $port } }
    throw "No free TCP port found between $Start and $End."
}

function Stop-ServiceIfPresent([string]$Name) {
    $service = Get-Service -Name $Name -ErrorAction SilentlyContinue
    if ($null -eq $service) { return }
    Write-InstallLog "Stopping service $Name"
    if ($service.Status -ne 'Stopped') {
        Stop-Service -Name $Name -Force -ErrorAction SilentlyContinue
        try { $service.WaitForStatus('Stopped', [TimeSpan]::FromSeconds(90)) }
        catch { throw "Service $Name did not stop within 90 seconds." }
    }
}

function Set-PostgresConfig {
    $conf = Join-Path $PgData 'postgresql.conf'
    $lines = @()
    if (Test-Path $conf) { $lines = @(Get-Content -LiteralPath $conf) }
    $marker = '# Attendance System installer settings'
    $index = -1
    for ($i = 0; $i -lt $lines.Count; $i++) { if ($lines[$i] -eq $marker) { $index = $i; break } }
    if ($index -ge 0) { $kept = if ($index -eq 0) { @() } else { $lines[0..($index - 1)] } } else { $kept = $lines }
    $managed = @(
        '',
        $marker,
        "listen_addresses = 'localhost'",
        "port = $PostgresPort",
        'max_connections = 100',
        'shared_buffers = 256MB',
        'logging_collector = on',
        "log_directory = 'log'",
        "log_filename = 'postgresql-%Y-%m-%d.log'",
        'log_rotation_age = 1d',
        'log_truncate_on_rotation = on'
    )
    $text = (@($kept) + $managed) -join "`r`n"
    [System.IO.File]::WriteAllText($conf, $text + "`r`n", [System.Text.UTF8Encoding]::new($false))
    New-Item -ItemType Directory -Force -Path (Join-Path $PgData 'log') | Out-Null
}

function Assert-ScramAuthentication {
    $hba = Join-Path $PgData 'pg_hba.conf'
    if (-not (Test-Path $hba)) { throw "PostgreSQL pg_hba.conf is missing: $hba" }
    $trust = @(Get-Content -LiteralPath $hba | Where-Object { $_ -match '^\s*(local|host|hostssl|hostnossl)\s+.*\s+(trust|md5|password)\s*$' })
    if ($trust.Count -gt 0) {
        throw 'The existing PostgreSQL cluster uses trust, md5 or cleartext password authentication. It was not modified. A DBA must restore SCRAM authentication, or restore the cluster from backup, then retry.'
    }
}

function Read-State {
    if (-not (Test-Path $StatePath)) { return }
    try {
        $obj = Read-JsonFile $StatePath 'Installation state'
        foreach ($property in $obj.PSObject.Properties) { $script:State[$property.Name] = $property.Value }
    } catch { Write-InstallLog ("Installation state is unreadable and will be rebuilt: " + $_.Exception.Message) }
}

function Read-ServiceBaseline {
    if (Test-Path -LiteralPath $ServiceBaselinePath) {
        try {
            $file = Get-Item -LiteralPath $ServiceBaselinePath -ErrorAction Stop
            if ($file.LastWriteTime -lt (Get-Date).AddMinutes(-120)) { throw 'the pre-install snapshot is stale' }
            $obj = Get-Content -LiteralPath $ServiceBaselinePath -Raw -ErrorAction Stop | ConvertFrom-Json -ErrorAction Stop
            if ($null -eq $obj -or $null -eq $obj.PSObject.Properties['services']) { throw 'the pre-install snapshot has no service list' }
            $parsed = @()
            foreach ($entry in @($obj.services)) {
                if ($null -eq $entry -or $null -eq $entry.PSObject.Properties['name']) { throw 'the pre-install snapshot contains an invalid service entry' }
                $parsed += [pscustomobject]@{
                    Name = [string]$entry.name
                    Exists = [bool]$entry.exists
                    Status = [string]$entry.status
                    StartType = [string]$entry.startType
                }
            }
            if ($parsed.Count -eq 0) { throw 'the pre-install snapshot is empty' }
            $script:ServiceBaseline = $parsed
            $script:ServiceBaselineSource = 'prepare-script'
            return
        } catch {
            Write-InstallLog ('Pre-install service baseline was not usable and will be recomputed: ' + $_.Exception.Message)
        }
    }
    $script:ServiceBaseline = @(Get-AttendanceServiceBaseline -Names @('AttendanceSystemApi', 'AttendanceSystemWorker', 'AttendanceSystemPostgres'))
    $script:ServiceBaselineSource = 'helper-startup'
}

function Format-ServiceBaseline {
    if (@($script:ServiceBaseline).Count -eq 0) { return 'unavailable' }
    $parts = @()
    foreach ($item in @($script:ServiceBaseline)) {
        if ($item.Exists) { $parts += ($item.Name + '=' + $item.Status) } else { $parts += ($item.Name + '=absent') }
    }
    return ($parts -join '; ')
}

function Format-CurrentServices {
    $parts = @()
    foreach ($name in @('AttendanceSystemApi', 'AttendanceSystemWorker', 'AttendanceSystemPostgres')) {
        $service = Get-Service -Name $name -ErrorAction SilentlyContinue
        if ($null -eq $service) { $parts += ($name + '=absent') } else { $parts += ($name + '=' + [string]$service.Status) }
    }
    return ($parts -join '; ')
}

function Format-CreatedServices {
    if ($script:CreatedServices.Count -eq 0) { return 'none' }
    return (@($script:CreatedServices) -join ', ')
}

function Invoke-SetupTool([string]$Arguments, [string]$Stage) {
    $setup = Join-Path $SetupDir 'AttendanceSystem.Setup.exe'
    if (-not (Test-Path $setup)) { throw "Setup tool not found: $setup" }
    Push-Location $SetupDir
    try { Invoke-Process $Stage $setup $Arguments @(0) | Out-Null } finally { Pop-Location }
}

function New-DiagnosticBundle([string]$Message, [string]$Line, [string]$ErrorType) {
    $stamp = (Get-Date -Format 'yyyyMMdd-HHmmss') + '-' + [Guid]::NewGuid().ToString('N')
    $work = Join-Path $env:TEMP ('attendance-diagnostics-' + $stamp)
    New-Item -ItemType Directory -Force -Path $work | Out-Null
    try {
        $summary = @(
            'Attendance System installation diagnostics',
            'Timestamp: ' + (Get-Date).ToString('o'),
            'Stage: ' + $script:Stage,
            'Error type: ' + $ErrorType,
            'Error: ' + (Protect-LogText $Message),
            'Script line: ' + $Line,
            'AppDir: ' + $AppDir,
            'DataDir: ' + $DataDir,
            'OS: ' + [System.Environment]::OSVersion.VersionString,
            '64-bit OS: ' + [System.Environment]::Is64BitOperatingSystem,
            'Reboot recommended: ' + $script:RebootRecommended,
            'Existing installation detected: ' + $script:ExistingInstallation,
            'Configuration written successfully: ' + $script:ConfigurationWritten,
            'Migrations started: ' + $script:MigrationsStarted,
            'Migrations completed: ' + $script:MigrationsCompleted,
            'Repair retry required: yes',
            'Application services are not restarted automatically.',
            '',
            'Services at installer start (source: ' + $script:ServiceBaselineSource + '):',
            '  ' + (Format-ServiceBaseline),
            '',
            'Services now:',
            '  ' + (Format-CurrentServices),
            '',
            'Services created during this run:',
            '  ' + (Format-CreatedServices)
        )
        if ($script:State.ContainsKey('apiPort')) {
            try {
                $health = Invoke-WebRequest -Uri ("http://127.0.0.1:" + $script:State['apiPort'] + "/health") -UseBasicParsing -TimeoutSec 3 -ErrorAction Stop
                $summary += ('API health: HTTP ' + $health.StatusCode)
            } catch { $summary += ('API health: unavailable (' + (Protect-LogText $_.Exception.Message) + ')') }
        }
        $summary | Set-Content -Path (Join-Path $work 'summary.txt') -Encoding UTF8
        Get-ChildItem -Path $LogsDir -File -Filter '*.log' -ErrorAction SilentlyContinue | ForEach-Object {
            $safe = Join-Path $work $_.Name
            $text = Get-Content -LiteralPath $_.FullName -Raw -ErrorAction SilentlyContinue
            [System.IO.File]::WriteAllText($safe, (Protect-LogText ([string]$text)), [System.Text.UTF8Encoding]::new($false))
        }
        $pgLog = Join-Path $PgData 'log'
        if (Test-Path $pgLog) {
            Get-ChildItem -Path $pgLog -File -Filter '*.log' -ErrorAction SilentlyContinue | Select-Object -Last 3 | ForEach-Object {
                $text = Get-Content -LiteralPath $_.FullName -Raw -ErrorAction SilentlyContinue
                [System.IO.File]::WriteAllText((Join-Path $work ('pg-' + $_.Name)), (Protect-LogText ([string]$text)), [System.Text.UTF8Encoding]::new($false))
            }
        }
        $zip = Join-Path $LogsDir ('diagnostics-' + $stamp + '.zip')
        Compress-Archive -Path (Join-Path $work '*') -DestinationPath $zip -Force
        $last = @(
            'Attendance System installation failed.',
            'Stage: ' + $script:Stage,
            'Error: ' + (Protect-LogText $Message),
            'Configuration written successfully: ' + $script:ConfigurationWritten,
            'Migrations started: ' + $script:MigrationsStarted,
            'Migrations completed: ' + $script:MigrationsCompleted,
            'Services at installer start: ' + (Format-ServiceBaseline),
            'Services now: ' + (Format-CurrentServices),
            'Services created during this run: ' + (Format-CreatedServices),
            'Repair retry required: yes. Existing service registrations are preserved; services may be stopped.',
            'Application services were not restarted automatically.',
            'Diagnostics: ' + $zip,
            'Do not delete C:\ProgramData\AttendanceSystem; it contains the database and activation state.'
        )
        [System.IO.File]::WriteAllText((Join-Path $LogsDir 'last-install-error.txt'), ($last -join "`r`n"), [System.Text.UTF8Encoding]::new($false))
        return $zip
    } catch {
        Write-InstallLog ('Could not build the full diagnostic bundle: ' + $_.Exception.Message)
        return ''
    } finally {
        Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
    }
}

try {
    $integrityHelper = Join-Path $PSScriptRoot 'InstallerIntegrity.ps1'
    if (-not (Test-Path -LiteralPath $integrityHelper -PathType Leaf)) { throw "Installer integrity helper is missing: $integrityHelper" }
    . $integrityHelper
    $serviceHelper = Join-Path $PSScriptRoot 'InstallerServices.ps1'
    if (-not (Test-Path -LiteralPath $serviceHelper -PathType Leaf)) { throw "Installer service helper is missing: $serviceHelper" }
    . $serviceHelper
    Protect-Path $DataDir $true
    foreach ($dir in @($SecretsDir, $ConfigDir, $LogsDir, $BackupsDir, $PhotoDir, $SnapshotDir)) { Protect-Path $dir $true }
    [System.IO.File]::WriteAllText($InstallLog, '', [System.Text.UTF8Encoding]::new($false))
    Protect-Path $InstallLog $false
    $script:LogReady = $true
    Read-State
    Read-ServiceBaseline
    Set-Stage 'preflight'
    Write-InstallLog ('AAA Attendance installer version ' + $AppVersion + ' starting')

    $identity = [System.Security.Principal.WindowsIdentity]::GetCurrent()
    $principal = New-Object System.Security.Principal.WindowsPrincipal($identity)
    if (-not $principal.IsInRole([System.Security.Principal.WindowsBuiltInRole]::Administrator)) {
        throw 'Administrator privileges are required. Right-click the installer and choose Run as administrator.'
    }
    if (-not [System.Environment]::Is64BitOperatingSystem) { throw 'A 64-bit Windows 10 or Windows 11 installation is required.' }
    $os = Get-CimInstance Win32_OperatingSystem -ErrorAction Stop
    if ($null -eq $os) { throw 'Windows version could not be detected.' }
    $build = [int]$os.BuildNumber
    if ($build -lt 17763) { throw "Windows build $build is not supported. Use Windows 10 1809 or later, or Windows 11 x64." }
    if ([int]$os.ProductType -ne 1) { Write-InstallLog "Windows Server build $build detected: automation acceptance is supported, but customer support is Windows 10/11 x64." }
    if (Test-PendingReboot) { throw 'Windows has a pending restart. Restart the computer, then run this installer again.' }
    foreach ($path in @($AppDir, $DataDir)) {
        if ($path -match '["|<>]') { throw "The path contains an unsupported character: $path" }
        if ($path.Length -gt 180) { throw "The path is too long for reliable PostgreSQL and Windows service operation: $path" }
        $free = Get-FreeSpaceMB $path
        if ($free -lt 3072) { throw "At least 3 GB of free space is required at $path (found $free MB)." }
    }
    if (-not (Test-Path (Join-Path $ApiDir 'AttendanceSystem.Api.exe'))) { throw 'API binaries are missing from the installation package.' }
    if (-not (Test-Path (Join-Path $WorkerDir 'AttendanceSystem.Worker.exe'))) { throw 'Worker binaries are missing from the installation package.' }
    if (-not (Test-Path (Join-Path $SetupDir 'AttendanceSystem.Setup.exe'))) { throw 'Setup tool is missing from the installation package.' }
    if (-not (Test-Path $PostgresZip)) { throw "PostgreSQL payload is missing: $PostgresZip" }
    if (-not (Test-Path $VcRedist)) { throw "Visual C++ runtime payload is missing: $VcRedist" }
    $probe = Join-Path $DataDir ('write-test-' + [Guid]::NewGuid().ToString('N') + '.tmp')
    [System.IO.File]::WriteAllText($probe, 'ok', [System.Text.UTF8Encoding]::new($false))
    Remove-Item -LiteralPath $probe -Force
    $otherPg = @(Get-Service -ErrorAction SilentlyContinue | Where-Object { $_.Name -match '(?i)postgres|pgsql' -and $_.Name -ne 'AttendanceSystemPostgres' })
    if ($otherPg.Count -gt 0) { Write-InstallLog ('Other PostgreSQL services detected; a free port will be selected: ' + (($otherPg | ForEach-Object { $_.Name }) -join ', ')) }
    Complete-Stage 'preflight'

    Set-Stage 'read-existing-configuration'
    $existing = $null
    $preExistingConnectionSecret = Test-Path $ConnectionSecretPath
    if (Test-Path $ConfigPath) {
        $existing = Read-JsonFile $ConfigPath 'Existing Attendance System configuration'
    } elseif (Test-Path $ApiConfigPath) {
        try {
            $candidate = Read-JsonFile $ApiConfigPath 'Existing API production configuration'
            if (Test-AttendanceRecoverableConfiguration $candidate) {
                $existing = $candidate
                Write-InstallLog 'Master configuration is missing; recovered installer-managed settings from the existing API production configuration.'
            } else {
                Write-InstallLog 'Existing API production configuration is incomplete and will not be used as a recovery source.'
            }
        } catch {
            Write-InstallLog ('Existing API production configuration could not be read for recovery: ' + $_.Exception.Message)
        }
    }
    # Managed Windows layout is fixed. Refuse custom crypto paths instead of silently replacing them.
    if ($null -ne $existing) {
        foreach ($spec in @(@('License','IntegrityKeyPath',$IntegrityKeyPath), @('License','IntegrityStatePath',$IntegrityStatePath), @('Backup','EncryptionKeyPath',$RecoveryKeyPath))) {
            $section = $existing.PSObject.Properties[$spec[0]]
            if ($null -ne $section -and $null -ne $section.Value) {
                $property = $section.Value.PSObject.Properties[$spec[1]]
                if ($null -ne $property -and -not [string]::IsNullOrWhiteSpace([string]$property.Value) -and
                    -not [string]::Equals([System.IO.Path]::GetFullPath([string]$property.Value), $spec[2], [StringComparison]::OrdinalIgnoreCase)) {
                    throw 'Existing custom recovery or licensing paths require an owner-reviewed migration; no keys were replaced.'
                }
            }
        }
    }
    $hadServicesBefore = @($script:ServiceBaseline | Where-Object { $_.Exists }).Count -gt 0
    $script:ExistingInstallation = ($null -ne $existing) -or $script:State.ContainsKey('version') -or ($script:State.ContainsKey('installation') -and [string]$script:State['installation'] -eq 'complete') -or $hadServicesBefore
    $databaseName = 'attendance'
    $databaseUser = 'attendance_app'
    $databasePassword = $null
    $jwtKey = $null
    if ($null -ne $existing -and $null -ne $existing.ConnectionStrings -and $null -ne $existing.ConnectionStrings.PSObject.Properties['Default'] -and -not [string]::IsNullOrWhiteSpace([string]$existing.ConnectionStrings.Default)) {
        $builder = New-Object System.Data.Common.DbConnectionStringBuilder
        $builder.set_ConnectionString([string]$existing.ConnectionStrings.Default)
        if (-not [string]::IsNullOrWhiteSpace([string]$builder['Database'])) { $databaseName = ([string]$builder['Database']).Trim() }
        if (-not [string]::IsNullOrWhiteSpace([string]$builder['Username'])) { $databaseUser = ([string]$builder['Username']).Trim() }
        if (-not [string]::IsNullOrWhiteSpace([string]$builder['Password'])) { $databasePassword = [string]$builder['Password'] }
        $parsedPort = 0
        if ([int]::TryParse([string]$builder['Port'], [ref]$parsedPort) -and $parsedPort -gt 0) { $PostgresPort = $parsedPort }
        if ($null -ne $existing.PSObject.Properties['ASPNETCORE_URLS']) {
            $match = [regex]::Match([string]$existing.ASPNETCORE_URLS, ':(\d+)')
            if ($match.Success) { $ApiPort = [int]$match.Groups[1].Value }
        }
        if ($null -ne $existing.PSObject.Properties['Jwt'] -and $null -ne $existing.Jwt.PSObject.Properties['Key']) { $jwtKey = [string]$existing.Jwt.Key }
    }
    if ($null -eq $databasePassword -and (Test-Path $ConnectionSecretPath)) { $databasePassword = (Get-Content -LiteralPath $ConnectionSecretPath -Raw).Trim() }
    if ($null -eq $jwtKey -and (Test-Path $JwtSecretPath)) { $jwtKey = (Get-Content -LiteralPath $JwtSecretPath -Raw).Trim() }
    if (-not [string]::IsNullOrEmpty($databasePassword) -and -not (Test-Path $ConnectionSecretPath)) { Write-ProtectedText $ConnectionSecretPath ($databasePassword + "`r`n") }
    if (-not [string]::IsNullOrEmpty($jwtKey) -and -not (Test-Path $JwtSecretPath)) { Write-ProtectedText $JwtSecretPath ($jwtKey + "`r`n") }
    if ($script:State.ContainsKey('databaseName') -and $databaseName -eq 'attendance') { $databaseName = [string]$script:State['databaseName'] }
    if ($script:State.ContainsKey('databaseUser') -and $databaseUser -eq 'attendance_app') { $databaseUser = [string]$script:State['databaseUser'] }
    if ($databaseName -notmatch '^[A-Za-z_][A-Za-z0-9_]{0,62}$') { throw "Database name is not a safe PostgreSQL identifier: $databaseName" }
    if ($databaseUser -notmatch '^[A-Za-z_][A-Za-z0-9_]{0,62}$') { throw "Database user is not a safe PostgreSQL identifier: $databaseUser" }
    if ($script:State.ContainsKey('pgPort') -and $PostgresPort -le 0) { $PostgresPort = [int]$script:State['pgPort'] }
    if ($script:State.ContainsKey('apiPort') -and $ApiPort -le 0) { $ApiPort = [int]$script:State['apiPort'] }

    Set-Stage 'stop-existing-services'
    foreach ($name in @('AttendanceSystemApi', 'AttendanceSystemWorker')) { Stop-ServiceIfPresent $name }
    Stop-ServiceIfPresent 'AttendanceSystemPostgres'
    Complete-Stage 'stop-existing-services'
    Get-NetFirewallRule -ErrorAction SilentlyContinue | Where-Object { $_.DisplayName -like 'Attendance System API*' } | Remove-NetFirewallRule -ErrorAction Stop

    Set-Stage 'choose-ports'
    if ($PostgresPort -le 0) { $PostgresPort = Find-FreePort 5432 5440 }
    elseif (Test-PortInUse $PostgresPort) { throw "PostgreSQL port $PostgresPort is used by another process. Close it or choose a different port in the saved configuration." }
    if ($ApiPort -le 0) { $ApiPort = Find-FreePort 5000 5010 }
    elseif (Test-PortInUse $ApiPort) { throw "Application port $ApiPort is used by another process. Close it and retry; the saved port was not changed." }
    $script:State['pgPort'] = $PostgresPort
    $script:State['apiPort'] = $ApiPort
    Save-State
    Write-InstallLog "Selected PostgreSQL port $PostgresPort and application port $ApiPort"
    Complete-Stage 'choose-ports'

    Set-Stage 'visual-cpp-runtime'
    $runtimePresent = (Test-Path (Join-Path $env:SystemRoot 'System32\vcruntime140.dll')) -and (Test-Path (Join-Path $env:SystemRoot 'System32\vcruntime140_1.dll')) -and (Test-Path (Join-Path $env:SystemRoot 'System32\msvcp140.dll'))
    if ($runtimePresent) {
        Write-InstallLog 'Microsoft Visual C++ runtime is already present; bundled installer will be skipped.'
    } else {
        $vc = Invoke-Process 'visual-cpp-runtime' $VcRedist '/install /quiet /norestart' @(0, 1638, 3010)
        if ($vc.ExitCode -eq 3010) { $script:RebootRecommended = $true; Write-InstallLog 'Visual C++ runtime requires a restart; continuing because the runtime is installed.' }
    }
    if (-not (Test-Path (Join-Path $env:SystemRoot 'System32\vcruntime140.dll')) -or -not (Test-Path (Join-Path $env:SystemRoot 'System32\vcruntime140_1.dll')) -or -not (Test-Path (Join-Path $env:SystemRoot 'System32\msvcp140.dll'))) {
        throw 'The Microsoft Visual C++ runtime is still missing after installation. Restart Windows and retry.'
    }
    Complete-Stage 'visual-cpp-runtime'

    Set-Stage 'postgres-extract'
    $requiredPg = @('initdb.exe', 'pg_ctl.exe', 'psql.exe', 'pg_isready.exe', 'createdb.exe', 'postgres.exe', 'pg_controldata.exe', 'pg_dump.exe', 'pg_restore.exe')
    $missing = @($requiredPg | Where-Object { -not (Test-Path (Join-Path $PgBin $_)) })
    if ($missing.Count -gt 0) {
        if (Test-Path $PgHome) { Remove-Item -LiteralPath $PgHome -Recurse -Force }
        Add-Type -AssemblyName System.IO.Compression.FileSystem
        New-Item -ItemType Directory -Force -Path $PgRoot | Out-Null
        Write-InstallLog 'Extracting PostgreSQL using compatible .NET ZIP extraction.'
        [System.IO.Compression.ZipFile]::ExtractToDirectory(
            [string]$PostgresZip,
            [string]$PgRoot
        )
        $missing = @($requiredPg | Where-Object { -not (Test-Path (Join-Path $PgBin $_)) })
        if ($missing.Count -gt 0) { throw ('PostgreSQL extraction is incomplete; missing: ' + ($missing -join ', ')) }
    }
    if (-not (Test-Path (Join-Path $PgHome 'share\timezone'))) { throw 'Bundled PostgreSQL is missing its timezone data.' }
    Complete-Stage 'postgres-extract'

    Set-Stage 'postgres-cluster'
    $freshDatabase = -not (Test-Path (Join-Path $PgData 'PG_VERSION'))
    if ($freshDatabase -and (Test-Path $PgData)) {
        $broken = $PgData + '.incomplete-' + (Get-Date -Format 'yyyyMMdd-HHmmss')
        Write-InstallLog "An incomplete PostgreSQL data directory was found; preserving it at $broken"
        Move-Item -LiteralPath $PgData -Destination $broken -Force
    }
    $superuserPassword = $null
    if ($freshDatabase) {
        $superuserPassword = New-RandomSecret 32
        Add-Secret $superuserPassword
        Write-ProtectedText $SuperuserPath ($superuserPassword + "`r`n")
        $initTemp = Join-Path $env:TEMP ('attendance-initdb-' + [Guid]::NewGuid().ToString('N'))
        New-Item -ItemType Directory -Force -Path $initTemp | Out-Null
        $pwFile = Join-Path $initTemp 'pw.txt'
        try {
            Protect-Path $initTemp $true
            [System.IO.File]::WriteAllText($pwFile, $superuserPassword, [System.Text.UTF8Encoding]::new($false))
            $currentSid = [System.Security.Principal.WindowsIdentity]::GetCurrent().User.Value
            Grant-Sid $initTemp $false $currentSid 'RX'
            Grant-Sid $pwFile $false $currentSid 'R'
            if ([System.IO.File]::ReadAllText($pwFile) -ne $superuserPassword) { throw 'The temporary initdb password file is not readable by the elevated installer process.' }
            $initArgs = '-D "' + $PgData + '" -U postgres --pwfile="' + $pwFile + '" --auth-host=scram-sha-256 --auth-local=scram-sha-256 -E UTF8 --locale=C'
            $pgParent = Split-Path -Parent $PgData
            New-Item -ItemType Directory -Force -Path $PgData | Out-Null
            Protect-Path $PgData $true

            $aclBackups = @()
            $aclIndex = 0
            foreach ($target in @($DataDir, $pgParent, $PgData)) {
                $aclIndex++
                $backup = Join-Path $initTemp ("acl-" + $aclIndex + ".txt")
                & icacls.exe $target /save $backup /Q | Out-Null
                if ($LASTEXITCODE -ne 0) {
                    throw "Could not save original directory permissions."
                }
                $aclBackups += [pscustomobject]@{
                    Parent = Split-Path -Parent $target
                    Backup = $backup
                }
            }

            try {
                Grant-Sid $DataDir $false $currentSid 'RX'
                Grant-Sid $pgParent $false $currentSid 'RX'
                Grant-Sid $PgData $true $currentSid 'M'

                Write-InstallLog 'Temporary restricted-token permissions prepared for PostgreSQL initdb.'

                $init = Invoke-Process 'postgres-initdb' (Join-Path $PgBin 'initdb.exe') $initArgs @(0)
            } finally {
                $restoreFailed = $false
                for ($i = $aclBackups.Count - 1; $i -ge 0; $i--) {
                    $entry = $aclBackups[$i]
                    & icacls.exe $entry.Parent /restore $entry.Backup /Q | Out-Null
                    if ($LASTEXITCODE -ne 0) {
                        $restoreFailed = $true
                        Write-InstallLog "ERROR: Original directory ACL restoration failed."
                    }
                }
                if ($restoreFailed) {
                    throw 'Could not restore all original directory permissions.'
                }
            }
            if (-not (Test-Path (Join-Path $PgData 'PG_VERSION'))) { throw 'PostgreSQL initdb did not create PG_VERSION.' }
        } finally {
            Remove-Item -LiteralPath $initTemp -Recurse -Force -ErrorAction SilentlyContinue
        }
    } else {
        if (-not (Test-Path $SuperuserPath)) { throw 'The existing PostgreSQL cluster is present but its protected superuser password is missing. Restore the file from a backup; the installer will not reset the database.' }
        $superuserPassword = (Get-Content -LiteralPath $SuperuserPath -Raw).Trim()
        Add-Secret $superuserPassword
        $control = Invoke-Captured 'postgres-control-check' (Join-Path $PgBin 'pg_controldata.exe') @('-D', $PgData)
        if ($control.ExitCode -ne 0) { throw 'The existing PostgreSQL cluster cannot be read. Restore the data directory from backup; it was not recreated.' }
    }
    Set-PostgresConfig
    Assert-ScramAuthentication
    Protect-Path $PgData $true
    Grant-Sid $PgData $true 'S-1-5-20' 'F'
    Grant-Sid $PgRoot $true 'S-1-5-20' 'RX'
    Grant-Sid $AppDir $false 'S-1-5-20' 'RX'
    Grant-Sid $DataDir $false 'S-1-5-20' 'RX'
    Grant-Sid (Join-Path $DataDir 'PostgreSQL') $false 'S-1-5-20' 'RX'
    Complete-Stage 'postgres-cluster'

    Set-Stage 'postgres-service'
    $pgCtl = Join-Path $PgBin 'pg_ctl.exe'
    $networkArgs = 'register -N AttendanceSystemPostgres -D "' + $PgData + '" -S auto -U "NT AUTHORITY\NetworkService"'
    $localSystemArgs = 'register -N AttendanceSystemPostgres -D "' + $PgData + '" -S auto'
    $pgRegistration = Get-AttendanceServiceRegistration 'AttendanceSystemPostgres'
    if ($null -eq $pgRegistration) {
        $registered = $false
        try {
            Invoke-Process 'register-postgres-network-service' $pgCtl $networkArgs | Out-Null
            $registered = $true
        } catch {
            Write-InstallLog ('NetworkService registration failed; using LocalSystem: ' + $_.Exception.Message)
        }
        if (-not $registered) {
            Invoke-Process 'register-postgres-local-system' $pgCtl $localSystemArgs | Out-Null
        }
        $pgRegistration = Get-AttendanceServiceRegistration 'AttendanceSystemPostgres'
        if ($null -eq $pgRegistration) { throw 'PostgreSQL service registration did not create AttendanceSystemPostgres.' }
        Add-AttendanceCreatedService 'AttendanceSystemPostgres'
    } else {
        Write-InstallLog 'Reusing existing AttendanceSystemPostgres service registration.'
    }

    $pgPath = [string]$pgRegistration.Cim.PathName
    try {
        $null = Assert-AttendancePostgresServiceRegistration -CommandLine $pgPath -ExpectedExecutable $pgCtl -ExpectedDataDirectory $PgData -ExpectedServiceName 'AttendanceSystemPostgres'
    } catch {
        throw ('The existing AttendanceSystemPostgres service registration is invalid or conflicting. The installer will not overwrite or reuse it. ' + $_.Exception.Message)
    }
    $pgAccountKey = Get-AttendanceServiceAccountKey ([string]$pgRegistration.Cim.StartName)
    if ($pgAccountKey -ne 'networkservice' -and $pgAccountKey -ne 'localsystem') {
        throw 'The existing AttendanceSystemPostgres service uses an unsupported account. The installer will not overwrite it.'
    }
    Invoke-AttendanceScEx 'service-AttendanceSystemPostgres-start' 'config "AttendanceSystemPostgres" start= auto'
    $pgRegistration = Get-AttendanceServiceRegistration 'AttendanceSystemPostgres'
    if ($null -eq $pgRegistration -or [string]$pgRegistration.Cim.StartMode -ne 'Auto') {
        throw 'AttendanceSystemPostgres is not configured for automatic startup.'
    }
    $pgService = Get-Service -Name 'AttendanceSystemPostgres' -ErrorAction Stop
    if ($pgService.Status -ne 'Running') {
        try {
            Start-Service -Name 'AttendanceSystemPostgres' -ErrorAction Stop
        } catch {
            if ($pgAccountKey -ne 'networkservice') { throw }
            Write-InstallLog 'PostgreSQL did not start under NetworkService; retrying under LocalSystem without removing the registration.'
            Invoke-AttendanceScEx 'service-AttendanceSystemPostgres-account-fallback' 'config "AttendanceSystemPostgres" obj= "LocalSystem"'
            Start-Service -Name 'AttendanceSystemPostgres' -ErrorAction Stop
        }
    }
    $pgReady = $false
    for ($i = 0; $i -lt 60; $i++) {
        $ready = Invoke-Captured 'postgres-readiness' (Join-Path $PgBin 'pg_isready.exe') @('-h', '127.0.0.1', '-p', [string]$PostgresPort, '-U', 'postgres') @(0, 1, 2)
        if ($ready.ExitCode -eq 0) { $pgReady = $true; break }
        Start-Sleep -Seconds 1
    }
    if (-not $pgReady) { throw 'PostgreSQL did not become ready within 60 seconds. See the diagnostic bundle and PostgreSQL log.' }
    Complete-Stage 'postgres-service'

    $listenHost = if ($OpenFirewall) { '0.0.0.0' } else { '127.0.0.1' }
    Set-Stage 'database-provisioning'
    if ($null -eq $superuserPassword -or $superuserPassword.Length -lt 8) { throw 'PostgreSQL superuser password is unavailable.' }
    Grant-Sid $SecretsDir $false 'S-1-5-19' 'RX'
    $quotedName = $databaseName.Replace("'", "''")
    $quotedUser = $databaseUser.Replace("'", "''")
    $dbExists = (Invoke-PsqlQuery 'postgres' "SELECT COUNT(*) FROM pg_database WHERE datname = '$quotedName'" 'database-lookup' $superuserPassword).Trim()
    $roleExists = (Invoke-PsqlQuery 'postgres' "SELECT COUNT(*) FROM pg_roles WHERE rolname = '$quotedUser'" 'role-lookup' $superuserPassword).Trim()
    if ($dbExists -eq '1' -and $null -eq $existing -and -not $preExistingConnectionSecret) {
        throw 'An application database already exists but no protected configuration or password was found. Manual recovery is required; the installer will not overwrite the database.'
    }
    if (($dbExists -eq '1' -or $roleExists -eq '1') -and [string]::IsNullOrWhiteSpace($databasePassword)) {
        throw 'An existing application database or role was found, but the protected application password could not be recovered. The installer will not generate a replacement or reset the database password. Restore database-password.txt or the master configuration from backup.'
    }
    if ($dbExists -ne '1' -and $roleExists -ne '1' -and ([string]::IsNullOrWhiteSpace($databasePassword) -or $databasePassword.Length -lt 16)) {
        $databasePassword = New-RandomSecret 32
        Write-ProtectedText $ConnectionSecretPath ($databasePassword + "`r`n")
    }
    Add-Secret $databasePassword
    if ($roleExists -ne '1') {
        $escapedPassword = $databasePassword.Replace("'", "''")
        $roleIdent = '"' + $databaseUser.Replace('"', '""') + '"'
        $roleSql = "CREATE ROLE $roleIdent LOGIN PASSWORD '$escapedPassword';"
        Invoke-PsqlInput 'postgres' $roleSql 'database-role-create' $superuserPassword
    }
    Set-Stage 'recovery-key'
    if (-not (Test-Path -LiteralPath $RecoveryKeyPath -PathType Leaf)) {
        if ($dbExists -eq '1') { throw 'Existing database requires an owner-provisioned recovery key before upgrade. Do not replace a lost key. See H13 owner procedure.' }
        Invoke-SetupTool 'backup-key create --confirm-new-key' 'backup-key-create'
    }
    Invoke-SetupTool 'backup-key check' 'backup-key-check'
    Complete-Stage 'recovery-key'

    if ($dbExists -ne '1') {
        $old = $env:PGPASSWORD
        $env:PGPASSWORD = $superuserPassword
        try { Invoke-Captured 'database-create' (Join-Path $PgBin 'createdb.exe') @('-h', '127.0.0.1', '-p', [string]$PostgresPort, '-U', 'postgres', '-O', $databaseUser, $databaseName) | Out-Null }
        finally { if ($null -eq $old) { Remove-Item Env:PGPASSWORD -ErrorAction SilentlyContinue } else { $env:PGPASSWORD = $old } }
    }
    $appCheck = Invoke-PsqlQuery $databaseName 'SELECT 1' 'database-app-login-check' $databasePassword $databaseUser
    if ($appCheck.Trim() -ne '1') { throw 'The application database login check failed. The existing database password was not changed. Restore the saved configuration or contact a PostgreSQL administrator.' }
    $script:State['databaseName'] = $databaseName
    $script:State['databaseUser'] = $databaseUser
    Save-State
    Complete-Stage 'database-provisioning'

    if ($dbExists -eq '1') {
        Set-Stage 'pre-upgrade-backup'
        $preUpgradeDir = Join-Path $BackupsDir 'pre-upgrade'

        # Reject invalid backup paths before modifying their permissions.
        if (Test-Path -LiteralPath $preUpgradeDir -ErrorAction Stop) {
            $backupItem = Get-Item -LiteralPath $preUpgradeDir -Force -ErrorAction Stop

            if ($backupItem.Attributes -band [System.IO.FileAttributes]::ReparsePoint) {
                throw 'The pre-upgrade backup path is a reparse point. No migrations were applied.'
            }

            if (-not $backupItem.PSIsContainer) {
                throw 'The pre-upgrade backup path is not a directory. No migrations were applied.'
            }
        } else {
            New-Item -ItemType Directory -Path $preUpgradeDir -ErrorAction Stop | Out-Null
        }

        $backupItem = Get-Item -LiteralPath $preUpgradeDir -Force -ErrorAction Stop

        if (-not $backupItem.PSIsContainer -or
            ($backupItem.Attributes -band [System.IO.FileAttributes]::ReparsePoint)) {
            throw 'The pre-upgrade backup directory is invalid. No migrations were applied.'
        }

        Protect-Path $preUpgradeDir $true
        $previousVersion = if ($script:State.ContainsKey('version') -and -not [string]::IsNullOrWhiteSpace([string]$script:State['version'])) { [string]$script:State['version'] } else { 'unknown' }
        $safePrevious = ($previousVersion -replace '[^A-Za-z0-9_.-]', '-')
        $stamp = (Get-Date -Format 'yyyyMMdd-HHmmss') + '-' + [Guid]::NewGuid().ToString('N')
        $dumpPath = Join-Path $preUpgradeDir ("pre-upgrade-$stamp-from-$safePrevious.dump")
        $encryptedPath = $dumpPath + ".enc"
        $dumpName = Split-Path -Leaf $encryptedPath
        $oldPassword = $env:PGPASSWORD
        $env:PGPASSWORD = $superuserPassword
        try {
            Invoke-Captured 'pre-upgrade-pg-dump' (Join-Path $PgBin 'pg_dump.exe') @('-h', '127.0.0.1', '-p', [string]$PostgresPort, '-U', 'postgres', '-d', $databaseName, '-Fc', '-f', $dumpPath) @(0) | Out-Null
            if (-not (Test-Path -LiteralPath $dumpPath) -or (Get-Item -LiteralPath $dumpPath).Length -lt 1024) { throw 'The pre-upgrade database backup was not created or is unexpectedly small. No migrations were applied.' }
            $listOutput = Invoke-Captured 'pre-upgrade-pg-restore-list' (Join-Path $PgBin 'pg_restore.exe') @('--list', $dumpPath) @(0)
            Invoke-Captured 'pre-upgrade-pg-restore-decode' (Join-Path $PgBin 'pg_restore.exe') @('--file', 'NUL', $dumpPath) @(0) | Out-Null
            if ([string]::IsNullOrWhiteSpace([string]$listOutput.Output)) { throw 'The pre-upgrade database backup could not be verified with pg_restore --list. No migrations were applied.' }
        } catch {
            if (Test-Path -LiteralPath $dumpPath) { Remove-Item -LiteralPath $dumpPath -Force -ErrorAction Stop }
            throw
        } finally {
            if ($null -eq $oldPassword) { Remove-Item Env:PGPASSWORD -ErrorAction SilentlyContinue } else { $env:PGPASSWORD = $oldPassword }
        }
        try {
            Protect-Path $dumpPath $false
            Invoke-SetupTool ('protect-upgrade-backup "' + $dumpPath + '" "' + $encryptedPath + '"') 'pre-upgrade-encrypt'
        } finally { if (Test-Path -LiteralPath $dumpPath) { Remove-Item -LiteralPath $dumpPath -Force -ErrorAction Stop } }
        $dumpPath = $encryptedPath
        Protect-Path $dumpPath $false
        $photoCount = if (Test-Path $PhotoDir) { @(Get-ChildItem -LiteralPath $PhotoDir -Recurse -File -ErrorAction SilentlyContinue).Count } else { 0 }
        $snapshotCount = if (Test-Path $SnapshotDir) { @(Get-ChildItem -LiteralPath $SnapshotDir -Recurse -File -ErrorAction SilentlyContinue).Count } else { 0 }
        $manifest = [pscustomobject]@{
            schemaVersion = 2
            encrypted = $true
            createdAt = (Get-Date).ToString('o')
            installerVersion = $AppVersion
            previousInstallerVersion = $previousVersion
            database = $databaseName
            dumpFile = $dumpName
            dumpBytes = (Get-Item -LiteralPath $dumpPath).Length
            dumpSha256 = (Get-Sha256 -Path $dumpPath)
            employeePhotoFiles = $photoCount
            attendanceSnapshotFiles = $snapshotCount
            photoDirectory = $PhotoDir
            snapshotDirectory = $SnapshotDir
            note = 'Encrypted database backup authenticated after pg_restore --list verification before migrations. Photo and snapshot files remain in place and are included in the retained ProgramData directory.'
        }
        $preUpgradeManifestPath = Join-Path $preUpgradeDir 'pre-upgrade-manifest.json'
        Write-ProtectedText $preUpgradeManifestPath ($manifest | ConvertTo-Json -Depth 6)
        $preUpgradeDumpPath = $dumpPath
        $script:State['lastPreUpgradeBackup'] = $dumpPath
        Save-State
        Write-InstallLog "Verified pre-upgrade backup: $dumpPath"
        Complete-Stage 'pre-upgrade-backup'
    }

    Set-Stage 'write-configuration'
    if ($null -eq $jwtKey -or $jwtKey.Length -lt 32) {
        if ($script:ExistingInstallation) {
            throw 'The protected JWT key is missing for an existing installation. The installer will not generate a replacement key. Restore jwt.key from backup and retry.'
        }
        $jwtKey = New-RandomSecret 64
        Write-ProtectedText $JwtSecretPath ($jwtKey + "`r`n")
    }
    Add-Secret $jwtKey
    if (-not (Test-Path $OwnerHashPath)) { throw 'The owner activation credential hash is missing. The software owner must provision it before building the installer.' }
    $ownerHash = (Get-Content -LiteralPath $OwnerHashPath -Raw).Trim()
    if ($ownerHash -notmatch '^\$2[aby]\$[0-9]{2}\$[./A-Za-z0-9]{53}$') { throw 'The installed owner credential hash is not a valid BCrypt hash.' }
    Protect-Path $OwnerHashPath $false
    Grant-Sid $OwnerHashPath $false 'S-1-5-19' 'R'
    if (-not (Test-Path $DeviceKeyPath)) {
        if ($script:ExistingInstallation) {
            throw 'The protected device credential key is missing for an existing installation. The installer will not generate a replacement key. Restore device-credentials.key from backup and retry.'
        }
        Write-ProtectedText $DeviceKeyPath ((New-RandomSecret 32) + "`r`n")
    }
    Grant-Sid $DeviceKeyPath $false 'S-1-5-19' 'R'

    $apiConfig = Get-Content -LiteralPath (Join-Path $ApiDir 'appsettings.json') -Raw | ConvertFrom-Json
    $apiOverlayPath = $ApiTemplatePath
    if (-not (Test-Path -LiteralPath $apiOverlayPath)) { $apiOverlayPath = $ApiConfigPath }
    if (Test-Path -LiteralPath $apiOverlayPath) { $overlay = Read-JsonFile $apiOverlayPath 'API configuration template'; Merge-Json $apiConfig $overlay }
    if ($null -eq $apiConfig.PSObject.Properties['ConnectionStrings'] -or $null -eq $apiConfig.ConnectionStrings) { Set-JsonProperty $apiConfig 'ConnectionStrings' ([pscustomobject]@{}) }
    $csBuilder = New-Object System.Data.Common.DbConnectionStringBuilder
    $csBuilder['Host'] = '127.0.0.1'
    $csBuilder['Port'] = $PostgresPort
    $csBuilder['Database'] = $databaseName
    $csBuilder['Username'] = $databaseUser
    $csBuilder['Password'] = $databasePassword
    $connectionString = $csBuilder.ConnectionString
    Set-JsonProperty $apiConfig.ConnectionStrings 'Default' $connectionString
    if ($null -eq $apiConfig.PSObject.Properties['Jwt'] -or $null -eq $apiConfig.Jwt) { Set-JsonProperty $apiConfig 'Jwt' ([pscustomobject]@{}) }
    Set-JsonProperty $apiConfig.Jwt 'Key' $jwtKey
    if ($null -eq $apiConfig.PSObject.Properties['License'] -or $null -eq $apiConfig.License) { Set-JsonProperty $apiConfig 'License' ([pscustomobject]@{}) }
    Set-JsonProperty $apiConfig.License 'OwnerCredentialHashPath' $OwnerHashPath
    Set-JsonProperty $apiConfig.License 'AllowRemoteSignup' $false
    Set-JsonProperty $apiConfig.License 'IntegrityRequired' $true
    Set-JsonProperty $apiConfig.License 'IntegrityKeyPath' $IntegrityKeyPath
    Set-JsonProperty $apiConfig.License 'IntegrityStatePath' $IntegrityStatePath
    Set-JsonProperty $apiConfig 'Backup' ([pscustomobject]@{ EncryptionKeyPath = $RecoveryKeyPath })
    if ($null -ne $existing -and $null -ne $existing.PSObject.Properties['License'] -and $null -ne $existing.License) {
        foreach ($name in @('PublicKeyPem', 'ProductName', 'WarningDays', 'GraceDays', 'HardwareId')) {
            if ($null -ne $existing.License.PSObject.Properties[$name]) { Set-JsonProperty $apiConfig.License $name $existing.License.$name }
        }
    }
    if ($null -ne $existing -and $null -ne $existing.PSObject.Properties['Vendor'] -and $null -ne $existing.Vendor) { Set-JsonProperty $apiConfig 'Vendor' $existing.Vendor }
    if ($null -eq $apiConfig.PSObject.Properties['Security'] -or $null -eq $apiConfig.Security) { Set-JsonProperty $apiConfig 'Security' ([pscustomobject]@{}) }
    Set-JsonProperty $apiConfig.Security 'DeviceCredentialKeyPath' $DeviceKeyPath
    Set-JsonProperty $apiConfig 'ASPNETCORE_URLS' "http://${listenHost}:$ApiPort"
    if ($null -eq $apiConfig.PSObject.Properties['EmployeePhotoStorage'] -or $null -eq $apiConfig.EmployeePhotoStorage) { Set-JsonProperty $apiConfig 'EmployeePhotoStorage' ([pscustomobject]@{}) }
    Set-JsonProperty $apiConfig.EmployeePhotoStorage 'Path' $PhotoDir
    if ($null -eq $apiConfig.PSObject.Properties['AttendanceSnapshotStorage'] -or $null -eq $apiConfig.AttendanceSnapshotStorage) { Set-JsonProperty $apiConfig 'AttendanceSnapshotStorage' ([pscustomobject]@{}) }
    Set-JsonProperty $apiConfig.AttendanceSnapshotStorage 'Path' $SnapshotDir
    if ($null -ne $apiConfig.PSObject.Properties['Serilog'] -and $null -ne $apiConfig.Serilog -and $null -ne $apiConfig.Serilog.PSObject.Properties['WriteTo']) {
        foreach ($sink in @($apiConfig.Serilog.WriteTo)) { if ($null -ne $sink -and $null -ne $sink.PSObject.Properties['Name'] -and $sink.Name -eq 'File') { if ($null -eq $sink.PSObject.Properties['Args']) { Set-JsonProperty $sink 'Args' ([pscustomobject]@{}) }; Set-JsonProperty $sink.Args 'path' (Join-Path $LogsDir 'api-.log') } }
    }
    $workerConfig = Get-Content -LiteralPath (Join-Path $WorkerDir 'appsettings.json') -Raw | ConvertFrom-Json
    if ($null -eq $workerConfig.PSObject.Properties['ConnectionStrings'] -or $null -eq $workerConfig.ConnectionStrings) { Set-JsonProperty $workerConfig 'ConnectionStrings' ([pscustomobject]@{}) }
    Set-JsonProperty $workerConfig.ConnectionStrings 'Default' $connectionString
    if ($null -eq $workerConfig.PSObject.Properties['Jwt'] -or $null -eq $workerConfig.Jwt) { Set-JsonProperty $workerConfig 'Jwt' ([pscustomobject]@{}) }
    Set-JsonProperty $workerConfig.Jwt 'Key' $jwtKey
    if ($null -eq $workerConfig.PSObject.Properties['License'] -or $null -eq $workerConfig.License) { Set-JsonProperty $workerConfig 'License' ([pscustomobject]@{}) }
    Set-JsonProperty $workerConfig.License 'OwnerCredentialHashPath' $OwnerHashPath
    foreach ($name in @('PublicKeyPem', 'ProductName', 'WarningDays', 'GraceDays', 'HardwareId')) {
        if ($null -ne $apiConfig.License.PSObject.Properties[$name]) { Set-JsonProperty $workerConfig.License $name $apiConfig.License.$name }
    }
    Set-JsonProperty $workerConfig.License 'AllowRemoteSignup' $false
    Set-JsonProperty $workerConfig.License 'IntegrityRequired' $true
    Set-JsonProperty $workerConfig.License 'IntegrityKeyPath' $IntegrityKeyPath
    Set-JsonProperty $workerConfig.License 'IntegrityStatePath' $IntegrityStatePath
    Set-JsonProperty $workerConfig 'Backup' ([pscustomobject]@{ EncryptionKeyPath = $RecoveryKeyPath })
    if ($null -eq $workerConfig.PSObject.Properties['Security'] -or $null -eq $workerConfig.Security) { Set-JsonProperty $workerConfig 'Security' ([pscustomobject]@{}) }
    Set-JsonProperty $workerConfig.Security 'DeviceCredentialKeyPath' $DeviceKeyPath
    if ($null -eq $workerConfig.PSObject.Properties['EmployeePhotoStorage'] -or $null -eq $workerConfig.EmployeePhotoStorage) { Set-JsonProperty $workerConfig 'EmployeePhotoStorage' ([pscustomobject]@{}) }
    Set-JsonProperty $workerConfig.EmployeePhotoStorage 'Path' $PhotoDir
    if ($null -eq $workerConfig.PSObject.Properties['AttendanceSnapshotStorage'] -or $null -eq $workerConfig.AttendanceSnapshotStorage) { Set-JsonProperty $workerConfig 'AttendanceSnapshotStorage' ([pscustomobject]@{}) }
    Set-JsonProperty $workerConfig.AttendanceSnapshotStorage 'Path' $SnapshotDir
    if ($null -ne $workerConfig.PSObject.Properties['Serilog'] -and $null -ne $workerConfig.Serilog -and $null -ne $workerConfig.Serilog.PSObject.Properties['WriteTo']) {
        foreach ($sink in @($workerConfig.Serilog.WriteTo)) { if ($null -ne $sink -and $null -ne $sink.PSObject.Properties['Name'] -and $sink.Name -eq 'File') { if ($null -eq $sink.PSObject.Properties['Args']) { Set-JsonProperty $sink 'Args' ([pscustomobject]@{}) }; Set-JsonProperty $sink.Args 'path' (Join-Path $LogsDir 'worker-.log') } }
    }
    $masterJson = $apiConfig | ConvertTo-Json -Depth 20
    Write-ProtectedText $ConfigPath $masterJson
    Write-ProtectedText $ApiConfigPath $masterJson
    Write-ProtectedText $WorkerConfigPath ($workerConfig | ConvertTo-Json -Depth 20)
    Grant-Sid $ConfigPath $false 'S-1-5-19' 'R'
    Grant-Sid $ApiConfigPath $false 'S-1-5-19' 'R'
    Grant-Sid $WorkerConfigPath $false 'S-1-5-19' 'R'
    Grant-Sid $ConfigDir $true 'S-1-5-19' 'RX'
    Grant-Sid $SecretsDir $false 'S-1-5-19' 'RX'
    if (-not (Test-Path -LiteralPath $IntegrityDir)) { New-Item -ItemType Directory -Path $IntegrityDir | Out-Null }
    Protect-Path $IntegrityDir $true
    Grant-Sid $IntegrityDir $true 'S-1-5-19' 'M'
    Grant-Sid $RecoveryKeyPath $false 'S-1-5-19' 'R'
    if (Test-Path -LiteralPath $IntegrityKeyPath) { Grant-Sid $IntegrityKeyPath $false 'S-1-5-19' 'R' }
    if (Test-Path -LiteralPath $IntegrityStatePath) { Grant-Sid $IntegrityStatePath $false 'S-1-5-19' 'M' }
    Grant-Sid $LogsDir $true 'S-1-5-19' 'M'
    Grant-Sid $BackupsDir $true 'S-1-5-19' 'M'
    Grant-Sid $PhotoDir $true 'S-1-5-19' 'M'
    Grant-Sid $SnapshotDir $true 'S-1-5-19' 'M'
    $script:ConfigurationWritten = $true
    Complete-Stage 'write-configuration'

    Set-Stage 'database-migrations'
    if ($null -ne $preUpgradeManifestPath) {
        $savedManifest = Read-JsonFile $preUpgradeManifestPath 'Pre-upgrade backup manifest'
        Assert-PreUpgradeBackupIntegrity -DumpPath ([string]$preUpgradeDumpPath) -Manifest $savedManifest
        Invoke-SetupTool ('verify-upgrade-backup "' + $preUpgradeDumpPath + '"') 'pre-upgrade-authenticate'
        Write-InstallLog "Re-verified pre-upgrade backup before migrations: $preUpgradeDumpPath"
    }
    $env:ConnectionStrings__Default = $connectionString
    try {
        $script:MigrationsStarted = $true
        Invoke-SetupTool 'migrate' 'database-migrate'
        $script:MigrationsCompleted = $true
        Invoke-SetupTool 'configure-defaults' 'database-defaults'
        $backupSqlPath = $BackupsDir.Replace("'", "''")
        Invoke-PsqlInput $databaseName ("INSERT INTO app_settings (key, value, updated_at) VALUES ('BackupDirectory', '" + $backupSqlPath + "', now()) ON CONFLICT (key) DO UPDATE SET value = EXCLUDED.value, updated_at = now() WHERE app_settings.value = 'backups';") 'database-backup-directory' $databasePassword $databaseUser
    } finally { Remove-Item Env:ConnectionStrings__Default -ErrorAction SilentlyContinue }
    $migrationCount = (Invoke-PsqlQuery $databaseName 'SELECT COUNT(*) FROM "__EFMigrationsHistory"' 'migration-count' $databasePassword $databaseUser).Trim()
    if ([int]$migrationCount -lt 1) { throw 'No Entity Framework migrations were applied.' }
    Write-InstallLog "Applied migrations: $migrationCount"
    Complete-Stage 'database-migrations'

    Set-Stage 'services'
    $apiExe = Join-Path $ApiDir 'AttendanceSystem.Api.exe'
    $workerExe = Join-Path $WorkerDir 'AttendanceSystem.Worker.exe'
    $apiBinary = '"' + $apiExe + '" --contentRoot "' + $ApiDir + '"'
    $workerBinary = '"' + $workerExe + '" --contentRoot "' + $WorkerDir + '"'
    $serviceEnvironment = @('ASPNETCORE_ENVIRONMENT=Production', 'DOTNET_ENVIRONMENT=Production', "ASPNETCORE_URLS=http://${listenHost}:$ApiPort", ("PATH=" + $PgBin + ';' + $env:Path))
    Ensure-AttendanceService -Name 'AttendanceSystemApi' -BinaryPathName $apiBinary -DisplayName 'Attendance System API' `
        -ExpectedExecutable $apiExe -ServiceAccount 'NT AUTHORITY\LocalService' -FallbackAccount 'LocalSystem' `
        -Dependency 'AttendanceSystemPostgres' -ConfigureRecoveryPolicy -EnvironmentVariables $serviceEnvironment | Out-Null
    Ensure-AttendanceService -Name 'AttendanceSystemWorker' -BinaryPathName $workerBinary -DisplayName 'Attendance System Worker' `
        -ExpectedExecutable $workerExe -ServiceAccount 'NT AUTHORITY\LocalService' -FallbackAccount 'LocalSystem' `
        -Dependency 'AttendanceSystemPostgres' -ConfigureRecoveryPolicy -EnvironmentVariables $serviceEnvironment | Out-Null
    Grant-Sid $AppDir $true 'S-1-5-19' 'RX'
    Grant-Sid $AppDir $true 'S-1-5-32-545' 'RX'
    Grant-Sid $DataDir $false 'S-1-5-19' 'RX'
    foreach ($name in @('AttendanceSystemApi', 'AttendanceSystemWorker')) {
        Start-Service -Name $name -ErrorAction Stop
        $service = Get-Service -Name $name -ErrorAction Stop
        try { $service.WaitForStatus('Running', [TimeSpan]::FromSeconds(60)) } catch { throw "Service $name did not reach Running state." }
    }
    $healthy = $false
    for ($i = 0; $i -lt 120; $i++) {
        try {
            $response = Invoke-WebRequest -Uri ("http://127.0.0.1:" + $ApiPort + "/health") -UseBasicParsing -TimeoutSec 3 -ErrorAction Stop
            if ($response.StatusCode -eq 200) { $healthy = $true; break }
        } catch { }
        Start-Sleep -Seconds 1
    }
    if (-not $healthy) { throw "The API did not become healthy on port $ApiPort. See the diagnostic bundle." }
    $frontend = Invoke-WebRequest -Uri ("http://127.0.0.1:" + $ApiPort + "/") -UseBasicParsing -TimeoutSec 5 -ErrorAction Stop
    if ($frontend.StatusCode -ne 200) { throw 'The frontend did not respond after installation.' }
    $onboarding = Invoke-WebRequest -Uri ("http://127.0.0.1:" + $ApiPort + "/onboarding") -UseBasicParsing -TimeoutSec 5 -ErrorAction Stop
    if ($onboarding.StatusCode -ne 200) { throw 'The activation screen did not respond after installation.' }
    $worker = $null
    for ($i = 0; $i -lt 30; $i++) {
        $worker = Get-Process -Name 'AttendanceSystem.Worker' -ErrorAction SilentlyContinue
        if ($null -eq $worker) { $worker = Get-CimInstance Win32_Process -Filter "Name='AttendanceSystem.Worker.exe'" -ErrorAction SilentlyContinue }
        if ($null -ne $worker) { break }
        Start-Sleep -Seconds 1
    }
    if ($null -eq $worker) { throw 'The Worker process is not running after service start.' }
    Complete-Stage 'services'

    Set-Stage 'firewall-and-launch'
    Get-NetFirewallRule -ErrorAction SilentlyContinue | Where-Object { $_.DisplayName -like 'Attendance System API*' } | Remove-NetFirewallRule -ErrorAction Stop
    if ($OpenFirewall) {
        New-NetFirewallRule -DisplayName ("Attendance System API ($ApiPort)") -Direction Inbound -Action Allow -Protocol TCP -LocalPort $ApiPort -Profile Domain,Private -RemoteAddress LocalSubnet -ErrorAction Stop | Out-Null
        $rule = Get-NetFirewallRule -DisplayName ("Attendance System API ($ApiPort)") -ErrorAction Stop
        if ($null -eq $rule) { throw 'The LAN firewall rule was not created.' }
        Write-InstallLog "Firewall rule added for TCP $ApiPort (Domain/Private only)"
    }
    $appUrl = "http://localhost:$ApiPort/"
    $onboardingUrl = $appUrl + 'onboarding'
    Write-ProtectedText (Join-Path $DataDir 'install-url.txt') ($appUrl + "`r`n")
    Grant-Sid (Join-Path $DataDir 'install-url.txt') $false 'S-1-5-32-545' 'R'
    Write-InstallLog 'Installation complete; the application is unactivated until the owner activates it.'
    Write-InstallLog ("URL: " + $appUrl)
    Write-InstallLog 'Customer data, activation state, secrets, logs and backups remain under the data directory.'
    $script:State['version'] = $AppVersion
    $script:State['completedAt'] = (Get-Date).ToString('o')
    Save-State
    Complete-Stage 'installation'
    if ($script:RebootRecommended) { Write-InstallLog 'A Windows restart is recommended to finish the Visual C++ runtime update.' }
    if ($LaunchBrowser) { Start-Process $onboardingUrl | Out-Null }
    exit 0
} catch {
    $message = [string]$_.Exception.Message
    $line = [string]$_.InvocationInfo.ScriptLineNumber
    Write-InstallLog ('ERROR in stage ' + $script:Stage + ': ' + $message)
    Write-InstallLog ('Script line: ' + $line)
    if ($script:MigrationsStarted -or $script:ConfigurationWritten) {
        foreach ($name in @('AttendanceSystemApi', 'AttendanceSystemWorker')) {
            try { Stop-ServiceIfPresent $name } catch { Write-InstallLog "Could not stop $name after failed installation; administrator intervention required." }
        }
        Write-InstallLog 'Application services were stopped for recovery. No automatic database rollback or key replacement was attempted.'
    }
    $bundle = New-DiagnosticBundle $message $line ([string]$_.Exception.GetType().FullName)
    if (-not [string]::IsNullOrEmpty($bundle)) { Write-InstallLog ('Diagnostic bundle: ' + $bundle) }
    exit 1
}
