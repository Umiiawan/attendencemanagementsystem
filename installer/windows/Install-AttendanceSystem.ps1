# Attendance System offline Windows installer helper.
# Runs from Inno Setup as Administrator. No secrets are accepted on the command line and none are written to the
# install log. Secrets are generated locally and stored only in protected files under ProgramData.
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string]$AppDir,
    [Parameter(Mandatory = $true)][string]$DataDir,
    [Parameter(Mandatory = $true)][string]$PostgresZip,
    [Parameter(Mandatory = $true)][string]$VcRedist,
    [int]$PostgresPort = 0,
    [int]$ApiPort = 0,
    [switch]$OpenFirewall,
    [switch]$LaunchBrowser
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

$AppDir = [System.IO.Path]::GetFullPath($AppDir)
$DataDir = [System.IO.Path]::GetFullPath($DataDir)
$Secrets = Join-Path $DataDir 'secrets'
$ConfigDir = Join-Path $DataDir 'config'
$Logs = Join-Path $DataDir 'logs'
$Backups = Join-Path $DataDir 'backups'
$PgRoot = Join-Path $AppDir 'PostgreSQL'
$PgHome = Join-Path $PgRoot 'pgsql'
$PgBin = Join-Path $PgHome 'bin'
$PgData = Join-Path $DataDir 'PostgreSQL\data'
$ApiDir = Join-Path $AppDir 'Api'
$WorkerDir = Join-Path $AppDir 'Worker'
$SetupDir = Join-Path $AppDir 'Setup'
$ConfigPath = Join-Path $ConfigDir 'appsettings.Production.json'
$InstallLog = Join-Path $Logs ('install-' + (Get-Date -Format 'yyyyMMdd-HHmmss') + '.log')

foreach ($dir in @($Secrets, $ConfigDir, $Logs, $Backups, (Join-Path $DataDir 'PostgreSQL'))) {
    New-Item -ItemType Directory -Force -Path $dir | Out-Null
}

function Write-InstallLog([string]$Message) {
    $line = '[' + (Get-Date -Format 's') + '] ' + $Message
    Add-Content -Path $InstallLog -Value $line -Encoding ASCII
    Write-Host $line
}

function Protect-Path([string]$Path, [bool]$IsDirectory) {
    if (-not (Test-Path $Path)) { return }
    $suffix = if ($IsDirectory) { ':(OI)(CI)F' } else { ':F' }
    & icacls.exe $Path /inheritance:r /grant:r ('*S-1-5-18' + $suffix) ('*S-1-5-32-544' + $suffix) | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "Could not restrict permissions on $Path." }
}

function New-RandomSecret([int]$Bytes) {
    $buffer = New-Object byte[] $Bytes
    $rng = [System.Security.Cryptography.RandomNumberGenerator]::Create()
    try { $rng.GetBytes($buffer) } finally { $rng.Dispose() }
    return ([Convert]::ToBase64String($buffer)).Replace('+', '-').Replace('/', '_').TrimEnd('=')
}

function Merge-Json($Base, $Overlay) {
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

function Test-PortFree([int]$Port) {
    if ($Port -le 0 -or $Port -gt 65535) { return $false }
    $listener = $null
    try {
        $listener = [System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Loopback, $Port)
        $listener.Start()
        return $true
    } catch { return $false }
    finally { if ($null -ne $listener) { try { $listener.Stop() } catch { } } }
}

function Find-FreePort([int]$Start, [int]$End) {
    for ($port = $Start; $port -le $End; $port++) { if (Test-PortFree $port) { return $port } }
    throw "No free TCP port found between $Start and $End."
}

function Stop-ServiceIfPresent([string]$Name) {
    $service = Get-Service -Name $Name -ErrorAction SilentlyContinue
    if ($null -eq $service) { return }
    Write-InstallLog "Stopping service $Name"
    try { Stop-Service -Name $Name -Force -ErrorAction Stop } catch { Write-InstallLog "Service $Name was already stopped" }
    $deadline = (Get-Date).AddSeconds(60)
    while ((Get-Service -Name $Name -ErrorAction SilentlyContinue).Status -ne 'Stopped' -and (Get-Date) -lt $deadline) {
        Start-Sleep -Seconds 1
    }
}

function Invoke-SetupTool([string]$Arguments) {
    $setup = Join-Path $SetupDir 'AttendanceSystem.Setup.exe'
    if (-not (Test-Path $setup)) { throw "Setup tool not found: $setup" }
    Push-Location $SetupDir
    try {
        $process = Start-Process -FilePath $setup -ArgumentList $Arguments -NoNewWindow -Wait -PassThru `
            -RedirectStandardOutput (Join-Path $Logs 'setup-out.log') -RedirectStandardError (Join-Path $Logs 'setup-err.log')
        if ($process.ExitCode -ne 0) { throw "Setup command '$Arguments' failed with exit code $($process.ExitCode). See $Logs." }
    } finally { Pop-Location }
}

try {
    Protect-Path $DataDir $true
    foreach ($dir in @($Secrets, $ConfigDir, $Logs, $Backups)) { Protect-Path $dir $true }
    Write-InstallLog 'Attendance System installation started'
    Protect-Path $InstallLog $false

    # Stop old services before replacing binaries or touching PostgreSQL.
    Stop-ServiceIfPresent 'AttendanceSystemApi'
    Stop-ServiceIfPresent 'AttendanceSystemWorker'
    Stop-ServiceIfPresent 'AttendanceSystemPostgres'
    # Remove old API/Worker registrations before deleting PostgreSQL, so no service dependency blocks it.
    foreach ($name in @('AttendanceSystemApi', 'AttendanceSystemWorker')) {
        if ($null -ne (Get-Service -Name $name -ErrorAction SilentlyContinue)) {
            & sc.exe delete $name | Out-Null
            Start-Sleep -Seconds 2
        }
    }

    Write-InstallLog 'Installing the Microsoft Visual C++ runtime (offline payload)'
    if (Test-Path $VcRedist) {
        $vc = Start-Process -FilePath $VcRedist -ArgumentList '/install', '/quiet', '/norestart' -Wait -PassThru
        if (@(0, 1638, 3010) -notcontains $vc.ExitCode) { throw "Visual C++ runtime installation failed with exit code $($vc.ExitCode)." }
    } else { throw "Bundled Visual C++ runtime not found: $VcRedist" }

    if (-not (Test-Path (Join-Path $PgBin 'pg_ctl.exe'))) {
        Write-InstallLog 'Extracting bundled PostgreSQL 16.10 for Windows x64'
        Expand-Archive -Path $PostgresZip -DestinationPath $PgRoot -Force
    }
    if (-not (Test-Path (Join-Path $PgBin 'pg_ctl.exe'))) { throw 'PostgreSQL extraction did not produce pg_ctl.exe.' }
    Remove-Item -Path $PostgresZip -Force -ErrorAction SilentlyContinue

    $existing = $null
    if (Test-Path $ConfigPath) {
        Write-InstallLog 'Existing protected configuration found; preserving database, subscription and encryption keys'
        $existing = Get-Content -Path $ConfigPath -Raw | ConvertFrom-Json
    }

    $databaseName = 'attendance'
    $databaseUser = 'attendance_app'
    $databasePassword = $null
    $jwtKey = $null
    if ($null -ne $existing -and $null -ne $existing.ConnectionStrings -and -not [string]::IsNullOrWhiteSpace($existing.ConnectionStrings.Default)) {
        $builder = New-Object System.Data.Common.DbConnectionStringBuilder
        $builder.ConnectionString = $existing.ConnectionStrings.Default
        $databaseName = [string]$builder['Database']
        $databaseUser = [string]$builder['Username']
        $databasePassword = [string]$builder['Password']
        if ($PostgresPort -le 0) { $PostgresPort = [int]$builder['Port'] }
        if ($ApiPort -le 0 -and -not [string]::IsNullOrWhiteSpace([string]$existing.ASPNETCORE_URLS)) {
            $match = [regex]::Match([string]$existing.ASPNETCORE_URLS, ':(\d+)')
            if ($match.Success) { $ApiPort = [int]$match.Groups[1].Value }
        }
        if ($null -ne $existing.Jwt) { $jwtKey = [string]$existing.Jwt.Key }
    }

    if ($PostgresPort -le 0) { $PostgresPort = Find-FreePort 5432 5440 }
    if ($ApiPort -le 0) { $ApiPort = Find-FreePort 5000 5010 }
    if (-not (Test-PortFree $ApiPort)) { $ApiPort = Find-FreePort 5000 5010 }
    if ($null -eq $databasePassword -or $databasePassword.Length -lt 16) { $databasePassword = New-RandomSecret 32 }
    if ($null -eq $jwtKey -or $jwtKey.Length -lt 32) { $jwtKey = New-RandomSecret 64 }

    $superuserFile = Join-Path $Secrets 'postgres-superuser.txt'
    $freshDatabase = -not (Test-Path (Join-Path $PgData 'PG_VERSION'))
    if ($freshDatabase) {
        Write-InstallLog 'Initializing the bundled PostgreSQL data directory'
        $superuserPassword = New-RandomSecret 32
        $pwFile = Join-Path $Secrets 'pg-initdb.pw'
        [System.IO.File]::WriteAllText($pwFile, $superuserPassword)
        try {
            Protect-Path $pwFile $false
            $currentSid = [System.Security.Principal.WindowsIdentity]::GetCurrent().User.Value
            & icacls.exe $pwFile /grant:r ("*" + $currentSid + ":R") | Out-Null
            if ($LASTEXITCODE -ne 0) {
                throw 'Could not grant temporary initdb password access.'
            }

            $initArgs = '-D "' + $PgData + '" -U postgres --pwfile="' + $pwFile + '" --auth-host=scram-sha-256 --auth-local=scram-sha-256 -E UTF8 --locale=C'

            $initProcess = Start-Process -FilePath (Join-Path $PgBin 'initdb.exe') `
                -ArgumentList $initArgs -NoNewWindow -Wait -PassThru `
                -RedirectStandardOutput (Join-Path $Logs 'initdb-out.log') `
                -RedirectStandardError (Join-Path $Logs 'initdb-err.log')

            if ($initProcess.ExitCode -ne 0) {
                throw "PostgreSQL initdb failed with exit code $($initProcess.ExitCode). See initdb-err.log."
            }
        } finally {
            Remove-Item -LiteralPath $pwFile -Force -ErrorAction SilentlyContinue
        }
        [System.IO.File]::WriteAllText($superuserFile, $superuserPassword)
        Protect-Path $superuserFile $false
    } else {
        Write-InstallLog 'Existing PostgreSQL data directory preserved'
        if (Test-Path $superuserFile) { $superuserPassword = (Get-Content -Path $superuserFile -Raw).Trim() }
    }

    $postgresConf = Join-Path $PgData 'postgresql.conf'
    $marker = '# Attendance System installer settings'
    if (-not (Select-String -Path $postgresConf -Pattern $marker -SimpleMatch -Quiet)) {
        Add-Content -Path $postgresConf -Encoding ASCII -Value @(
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
    }
    New-Item -ItemType Directory -Force -Path (Join-Path $PgData 'log') | Out-Null
    Protect-Path $PgData $true

    Write-InstallLog 'Registering the PostgreSQL service'
    $pgService = Get-Service -Name 'AttendanceSystemPostgres' -ErrorAction SilentlyContinue
    if ($null -ne $pgService) { & sc.exe delete AttendanceSystemPostgres | Out-Null; Start-Sleep -Seconds 2 }
    & (Join-Path $PgBin 'pg_ctl.exe') register -N AttendanceSystemPostgres -D $PgData -S auto | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'Could not register the PostgreSQL service.' }
    Start-Service -Name 'AttendanceSystemPostgres'
    $ready = $false
    for ($i = 0; $i -lt 60; $i++) {
        & (Join-Path $PgBin 'pg_isready.exe') -h 127.0.0.1 -p $PostgresPort -U postgres -q | Out-Null
        if ($LASTEXITCODE -eq 0) { $ready = $true; break }
        Start-Sleep -Seconds 1
    }
    if (-not $ready) { throw 'PostgreSQL did not become ready.' }

    if ($freshDatabase -or $null -eq $existing) {
        Write-InstallLog 'Creating or resuming application database provisioning'

        if ([string]::IsNullOrWhiteSpace($superuserPassword)) {
            throw 'PostgreSQL superuser password is unavailable.'
        }

        $env:PGPASSWORD = $superuserPassword

        try {
            $psql = Join-Path $PgBin 'psql.exe'

            $dbResult = & $psql -h 127.0.0.1 -p $PostgresPort -U postgres -d postgres -v ON_ERROR_STOP=1 -tAc "SELECT COUNT(*) FROM pg_database WHERE datname='$databaseName'"

            if ($LASTEXITCODE -ne 0) {
                throw 'Application database lookup failed.'
            }

            $dbExists = ([string]$dbResult).Trim()

            if ($dbExists -eq '1' -and $null -eq $existing) {
                throw 'Existing application database found without saved configuration. Manual recovery required.'
            }

            $roleResult = & $psql -h 127.0.0.1 -p $PostgresPort -U postgres -d postgres -v ON_ERROR_STOP=1 -tAc "SELECT COUNT(*) FROM pg_roles WHERE rolname='$databaseUser'"

            if ($LASTEXITCODE -ne 0) {
                throw 'Application database role lookup failed.'
            }

            $roleExists = ([string]$roleResult).Trim()

            if ($roleExists -eq '1') {
                $roleSql = "ALTER ROLE $databaseUser WITH LOGIN PASSWORD '$databasePassword';"
            } else {
                $roleSql = "CREATE ROLE $databaseUser WITH LOGIN PASSWORD '$databasePassword';"
            }

            $roleSql | & $psql -h 127.0.0.1 -p $PostgresPort -U postgres -d postgres -v ON_ERROR_STOP=1 | Out-Null

            if ($LASTEXITCODE -ne 0) {
                throw 'Could not create the application database role.'
            }

            if ($dbExists -eq '0') {
                & (Join-Path $PgBin 'createdb.exe') -h 127.0.0.1 -p $PostgresPort -U postgres -O $databaseUser $databaseName

                if ($LASTEXITCODE -ne 0) {
                    throw 'Could not create the application database.'
                }
            }

            Write-InstallLog 'Application database provisioning completed'

        } finally {
            Remove-Item Env:PGPASSWORD -ErrorAction SilentlyContinue
        }
    }

    $connectionString = "Host=127.0.0.1;Port=$PostgresPort;Database=$databaseName;Username=$databaseUser;Password=$databasePassword"
    $ownerHashPath = Join-Path $Secrets 'owner-credential.hash'
    $deviceKeyPath = Join-Path $Secrets 'device-credentials.key'
    if (-not (Test-Path $deviceKeyPath)) {
        $deviceKey = New-RandomSecret 32
        [System.IO.File]::WriteAllText($deviceKeyPath, $deviceKey + "`r`n")
        Protect-Path $deviceKeyPath $false
    }
    if (-not (Test-Path $ownerHashPath)) {
        if ($freshDatabase) { throw 'The owner activation credential hash was not installed. The software owner must provision it before building the installer.' }
        Write-InstallLog 'WARNING: owner activation hash is missing; existing owner credential is preserved only if present.'
    } else {
        $ownerHash = (Get-Content -Path $ownerHashPath -Raw).Trim()
        if ($ownerHash -notmatch '^\$2[aby]\$[0-9]{2}\$[./A-Za-z0-9]{53}$') { throw 'The installed owner credential hash is not a valid BCrypt hash.' }
        Protect-Path $ownerHashPath $false
    }

    $apiConfig = Get-Content -Path (Join-Path $ApiDir 'appsettings.json') -Raw | ConvertFrom-Json
    $apiProductionPath = Join-Path $ApiDir 'appsettings.Production.json'
    if (Test-Path $apiProductionPath) {
        $apiOverlay = Get-Content -Path $apiProductionPath -Raw | ConvertFrom-Json
        Merge-Json $apiConfig $apiOverlay
    }
    if ($null -eq $apiConfig.ConnectionStrings) { Set-JsonProperty $apiConfig 'ConnectionStrings' ([pscustomobject]@{}) }
    Set-JsonProperty $apiConfig.ConnectionStrings 'Default' $connectionString
    if ($null -eq $apiConfig.Jwt) { Set-JsonProperty $apiConfig 'Jwt' ([pscustomobject]@{}) }
    Set-JsonProperty $apiConfig.Jwt 'Key' $jwtKey
    if ($null -eq $apiConfig.License) { Set-JsonProperty $apiConfig 'License' ([pscustomobject]@{}) }
    Set-JsonProperty $apiConfig.License 'OwnerCredentialHashPath' $ownerHashPath
    Set-JsonProperty $apiConfig.License 'AllowRemoteSignup' $false
    # Preserve owner-approved license settings and branding on upgrade; the master config is the source of truth.
    if ($null -ne $existing -and $null -ne $existing.License) {
        foreach ($name in @('PublicKeyPem', 'ProductName', 'WarningDays', 'GraceDays', 'HardwareId', 'AllowRemoteSignup')) {
            if ($null -ne $existing.License.PSObject.Properties[$name]) { Set-JsonProperty $apiConfig.License $name $existing.License.$name }
        }
    }
    if ($null -ne $existing -and $null -ne $existing.Vendor) { Set-JsonProperty $apiConfig 'Vendor' $existing.Vendor }
    if ($null -eq $apiConfig.Security) { Set-JsonProperty $apiConfig 'Security' ([pscustomobject]@{}) }
    Set-JsonProperty $apiConfig.Security 'DeviceCredentialKeyPath' $deviceKeyPath
    Set-JsonProperty $apiConfig 'ASPNETCORE_URLS' "http://0.0.0.0:$ApiPort"
    if ($null -ne $apiConfig.Serilog -and $null -ne $apiConfig.Serilog.WriteTo) {
        foreach ($sink in @($apiConfig.Serilog.WriteTo)) { if ($sink.Name -eq 'File') { Set-JsonProperty $sink.Args 'path' (Join-Path $Logs 'api-.log') } }
    }

    $workerBasePath = Join-Path $WorkerDir 'appsettings.json'
    $workerConfig = Get-Content -Path $workerBasePath -Raw | ConvertFrom-Json
    if ($null -eq $workerConfig.ConnectionStrings) { Set-JsonProperty $workerConfig 'ConnectionStrings' ([pscustomobject]@{}) }
    Set-JsonProperty $workerConfig.ConnectionStrings 'Default' $connectionString
    if ($null -eq $workerConfig.Jwt) { Set-JsonProperty $workerConfig 'Jwt' ([pscustomobject]@{}) }
    Set-JsonProperty $workerConfig.Jwt 'Key' $jwtKey
    if ($null -eq $workerConfig.License) { Set-JsonProperty $workerConfig 'License' ([pscustomobject]@{}) }
    Set-JsonProperty $workerConfig.License 'OwnerCredentialHashPath' $ownerHashPath
    Set-JsonProperty $workerConfig.License 'AllowRemoteSignup' $false
    if ($null -eq $workerConfig.Security) { Set-JsonProperty $workerConfig 'Security' ([pscustomobject]@{}) }
    Set-JsonProperty $workerConfig.Security 'DeviceCredentialKeyPath' $deviceKeyPath
    if ($null -ne $workerConfig.Serilog -and $null -ne $workerConfig.Serilog.WriteTo) {
        foreach ($sink in @($workerConfig.Serilog.WriteTo)) { if ($sink.Name -eq 'File') { Set-JsonProperty $sink.Args 'path' (Join-Path $Logs 'worker-.log') } }
    }

    $jsonOptions = @{ Depth = 20 }
    $masterJson = $apiConfig | ConvertTo-Json @jsonOptions
    [System.IO.File]::WriteAllText($ConfigPath, $masterJson, [System.Text.UTF8Encoding]::new($false))
    Protect-Path $ConfigPath $false
    [System.IO.File]::WriteAllText((Join-Path $ApiDir 'appsettings.Production.json'), $masterJson, [System.Text.UTF8Encoding]::new($false))
    Protect-Path (Join-Path $ApiDir 'appsettings.Production.json') $false
    [System.IO.File]::WriteAllText((Join-Path $WorkerDir 'appsettings.Production.json'), ($workerConfig | ConvertTo-Json @jsonOptions), [System.Text.UTF8Encoding]::new($false))
    Protect-Path (Join-Path $WorkerDir 'appsettings.Production.json') $false

    Write-InstallLog 'Applying database migrations and defaults'
    $env:ConnectionStrings__Default = $connectionString
    try {
        Invoke-SetupTool 'migrate'
        Invoke-SetupTool 'configure-defaults'
    } finally { Remove-Item Env:ConnectionStrings__Default -ErrorAction SilentlyContinue }

    Write-InstallLog 'Registering the API and Worker services'
    foreach ($name in @('AttendanceSystemApi', 'AttendanceSystemWorker')) {
        $service = Get-Service -Name $name -ErrorAction SilentlyContinue
        if ($null -ne $service) { & sc.exe delete $name | Out-Null; Start-Sleep -Seconds 2 }
    }
    $apiExe = Join-Path $ApiDir 'AttendanceSystem.Api.exe'
    $workerExe = Join-Path $WorkerDir 'AttendanceSystem.Worker.exe'
    New-Service -Name 'AttendanceSystemApi' -BinaryPathName ('"' + $apiExe + '"') -DisplayName 'Attendance System API' -StartupType Automatic | Out-Null
    New-Service -Name 'AttendanceSystemWorker' -BinaryPathName ('"' + $workerExe + '"') -DisplayName 'Attendance System Worker' -StartupType Automatic | Out-Null
    & sc.exe config AttendanceSystemApi depend= AttendanceSystemPostgres | Out-Null
    & sc.exe config AttendanceSystemWorker depend= AttendanceSystemPostgres | Out-Null
    & sc.exe failure AttendanceSystemApi reset= 86400 actions= restart/5000/restart/5000/restart/5000 | Out-Null
    & sc.exe failure AttendanceSystemWorker reset= 86400 actions= restart/5000/restart/5000/restart/5000 | Out-Null
    foreach ($name in @('AttendanceSystemApi', 'AttendanceSystemWorker')) {
        New-ItemProperty -Path ("HKLM:\SYSTEM\CurrentControlSet\Services\" + $name) -Name Environment -PropertyType MultiString -Value @('ASPNETCORE_ENVIRONMENT=Production', 'DOTNET_ENVIRONMENT=Production') -Force | Out-Null
    }

    Start-Service -Name 'AttendanceSystemApi'
    Start-Service -Name 'AttendanceSystemWorker'
    $healthy = $false
    for ($i = 0; $i -lt 120; $i++) {
        try {
            $response = Invoke-WebRequest -Uri ("http://127.0.0.1:" + $ApiPort + "/health") -UseBasicParsing -TimeoutSec 3
            if ($response.StatusCode -eq 200) { $healthy = $true; break }
        } catch { }
        Start-Sleep -Seconds 1
    }
    if (-not $healthy) { throw "The API did not become healthy on port $ApiPort. See $Logs." }

    if ($OpenFirewall) {
        $ruleName = "Attendance System API ($ApiPort)"
        Get-NetFirewallRule -DisplayName $ruleName -ErrorAction SilentlyContinue | Remove-NetFirewallRule -ErrorAction SilentlyContinue
        New-NetFirewallRule -DisplayName $ruleName -Direction Inbound -Action Allow -Protocol TCP -LocalPort $ApiPort -Profile Domain,Private | Out-Null
        Write-InstallLog "Firewall rule added for TCP $ApiPort (Domain/Private profiles)"
    }

    $appUrl = "http://localhost:$ApiPort/onboarding"
    [System.IO.File]::WriteAllText((Join-Path $DataDir 'install-url.txt'), $appUrl)
    [System.IO.File]::WriteAllText((Join-Path $AppDir 'AttendanceSystem.url'), "[InternetShortcut]`r`nURL=$appUrl`r`n")
    Write-InstallLog 'The application starts unactivated; opening the owner activation screen.'
    Write-InstallLog "Installation complete: http://localhost:$ApiPort/onboarding"
    Write-InstallLog "Services: AttendanceSystemApi, AttendanceSystemWorker, AttendanceSystemPostgres"
    Write-InstallLog "Data, subscription, logs, backups and protected secrets remain under $DataDir"
    if ($LaunchBrowser) { Start-Process ("http://localhost:" + $ApiPort + "/onboarding") | Out-Null }
    exit 0
} catch {
    Write-InstallLog ("ERROR: " + $_.Exception.Message)
    Write-InstallLog ("Script line: " + $_.InvocationInfo.ScriptLineNumber)
    exit 1
}
