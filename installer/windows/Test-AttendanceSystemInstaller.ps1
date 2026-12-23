# Windows acceptance test. Runs on a disposable GitHub Windows Server runner as Administrator.
# It never uses the production owner credential; TEST_OWNER_CREDENTIAL and TEST_OWNER_CREDENTIAL_HASH must be
# isolated test secrets. No credential, password or token is written to the report.
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string]$Installer,
    [string]$AppDir = 'C:\AttendanceSystem',
    [string]$DataDir = 'C:\ProgramData\AttendanceSystem',
    [string]$OutputDir = 'release\acceptance'
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'
$script:Results = New-Object System.Collections.Generic.List[object]
$script:Token = $null
$script:AdminUser = 'acceptance-admin'
$script:AdminPassword = 'Acc-' + [Guid]::NewGuid().ToString('N') + '!aA1'
. (Join-Path $PSScriptRoot 'InstallerIntegrity.ps1')

function Record([string]$Name, [string]$Status, [string]$Detail = '') {
    $script:Results.Add([pscustomobject]@{ name = $Name; status = $Status; detail = $Detail; at = (Get-Date).ToString('o') })
    Write-Host "[$Status] $Name $Detail"
}

function Get-AppPort {
    $urlFile = Join-Path $DataDir 'install-url.txt'
    if (-not (Test-Path $urlFile)) { throw 'install-url.txt is missing.' }
    $url = (Get-Content -LiteralPath $urlFile -Raw).Trim()
    $match = [regex]::Match($url, ':(\d+)/')
    if (-not $match.Success) { throw 'The installed application port could not be read.' }
    return [int]$match.Groups[1].Value
}

function Wait-Health([int]$Port) {
    for ($i = 0; $i -lt 120; $i++) {
        try {
            $r = Invoke-WebRequest -Uri "http://127.0.0.1:$Port/health" -UseBasicParsing -TimeoutSec 3 -ErrorAction Stop
            if ($r.StatusCode -eq 200) { return }
        } catch { }
        Start-Sleep -Seconds 1
    }
    throw "API health did not become ready on port $Port."
}

function Assert-Services {
    foreach ($name in @('AttendanceSystemApi', 'AttendanceSystemWorker', 'AttendanceSystemPostgres')) {
        $svc = Get-Service -Name $name -ErrorAction Stop
        if ($svc.Status -ne 'Running') { throw "Service $name is $($svc.Status), expected Running." }
    }
}

function Get-Connection {
    $configPath = Join-Path $DataDir 'config\appsettings.Production.json'

    if (-not (Test-Path -LiteralPath $configPath)) {
        throw 'Protected application configuration is missing.'
    }

    $config = Get-Content -LiteralPath $configPath -Raw | ConvertFrom-Json
    $connectionString = [string]$config.ConnectionStrings.Default

    if ([string]::IsNullOrWhiteSpace($connectionString)) {
        throw 'ConnectionStrings.Default is empty.'
    }

    $builder = [System.Data.Common.DbConnectionStringBuilder]::new()
    $builder.set_ConnectionString($connectionString)

    function Read-ConnectionValue {
        param([string[]]$Names)

        foreach ($name in $Names) {
            if ($builder.ContainsKey($name)) {
                $value = [string]$builder.get_Item($name)
                if (-not [string]::IsNullOrWhiteSpace($value)) {
                    return $value
                }
            }
        }

        throw "Required connection field missing: $($Names[0])"
    }

    $hostValue = Read-ConnectionValue -Names @('Host', 'Server')
    $portValue = Read-ConnectionValue -Names @('Port')
    $dbValue = Read-ConnectionValue -Names @('Database', 'Initial Catalog')
    $userValue = Read-ConnectionValue -Names @('Username', 'User ID', 'User Name', 'UID')
    $passwordValue = Read-ConnectionValue -Names @('Password', 'PWD')

    $parsedPort = 0

    if (-not [int]::TryParse($portValue, [ref]$parsedPort) -or
        $parsedPort -lt 1 -or $parsedPort -gt 65535) {
        throw 'Invalid database port.'
    }

    Write-Host '[PASS] All required database connection fields parsed.'

    return [pscustomobject]@{
        Host = $hostValue
        Port = $parsedPort
        Database = $dbValue
        User = $userValue
        Password = $passwordValue
    }
}

function Invoke-TestPsql([string]$Database, [string]$Sql, [string]$User, [string]$Password, [int]$Port) {
    $psql = Join-Path $AppDir 'PostgreSQL\pgsql\bin\psql.exe'

    if (-not (Test-Path -LiteralPath $psql)) {
        throw 'psql.exe is missing after installation.'
    }

    if ([string]::IsNullOrWhiteSpace($Database)) {
        throw 'Acceptance database name is missing.'
    }

    if ([string]::IsNullOrWhiteSpace($User)) {
        throw 'Acceptance database username is missing.'
    }

    if ([string]::IsNullOrWhiteSpace($Password)) {
        throw 'Acceptance database password is missing.'
    }

    if ($Port -lt 1 -or $Port -gt 65535) {
        throw 'Acceptance database port is invalid.'
    }

    $old = $env:PGPASSWORD
    $oldTimeout = $env:PGCONNECT_TIMEOUT
    $oldPreference = $ErrorActionPreference
    $env:PGPASSWORD = $Password
    $env:PGCONNECT_TIMEOUT = '10'

    Write-Host "[DB] Testing localhost:$Port; database and username validated."

    try {
        $ErrorActionPreference = 'Continue'

        $query = $Sql.Trim()
        if (-not $query.EndsWith(';')) {
            $query += ';'
        }

        $out = $query | & $psql -h 127.0.0.1 -p $Port -U $User -d $Database -X -A -t -w -v ON_ERROR_STOP=1 -f - 2>&1
        $code = [int]$LASTEXITCODE

        $message = ($out | Out-String).Trim()

        if ($code -ne 0) {
            $category = 'Unclassified PostgreSQL failure'

            if ($message -match 'password authentication failed') {
                $category = 'Password authentication failed'
            } elseif ($message -match 'connection refused') {
                $category = 'Connection refused'
            } elseif ($message -match 'timeout expired|timed out') {
                $category = 'Connection timeout'
            } elseif ($message -match 'database .* does not exist') {
                $category = 'Database does not exist'
            } elseif ($message -match 'role .* does not exist') {
                $category = 'Database role does not exist'
            } elseif ($message -match 'no pg_hba.conf entry') {
                $category = 'PostgreSQL authentication rule rejected connection'
            }

            throw "psql failed: exit=$code; category=$category; port=$Port"
        }

        return $message
    } finally {
        $ErrorActionPreference = $oldPreference

        if ($null -eq $old) {
            Remove-Item Env:PGPASSWORD -ErrorAction SilentlyContinue
        } else {
            $env:PGPASSWORD = $old
        }

        if ($null -eq $oldTimeout) {
            Remove-Item Env:PGCONNECT_TIMEOUT -ErrorAction SilentlyContinue
        } else {
            $env:PGCONNECT_TIMEOUT = $oldTimeout
        }
    }
}


function Assert-NetworkMode([string]$Label, [string]$Mode) {
    $port = Get-AppPort
    $listeners = @(Get-NetTCPConnection -State Listen -LocalPort $port -ErrorAction SilentlyContinue)
    if ($listeners.Count -eq 0) { throw 'No TCP listener was found for the application port.' }
    $rules = @(Get-NetFirewallRule -ErrorAction SilentlyContinue | Where-Object { $_.DisplayName -like 'Attendance System API*' })
    if ($Mode -eq 'localhost') {
        $public = @($listeners | Where-Object { $_.LocalAddress -notin @('127.0.0.1', '::1') })
        if ($public.Count -gt 0) { throw "The default installation listened on a non-loopback address: $($public.LocalAddress -join ', ')" }
        if ($rules.Count -ne 0) { throw 'A LAN firewall rule exists even though LAN access was not selected.' }
        Record "$Label-localhost-only" PASS
    } elseif ($Mode -eq 'lan') {
        $lan = @($listeners | Where-Object { $_.LocalAddress -in @('0.0.0.0', '::') })
        if ($lan.Count -eq 0) { throw 'LAN mode was selected but the API did not bind to all interfaces.' }
        if ($rules.Count -eq 0) { throw 'LAN mode was selected but no scoped firewall rule was created.' }
        if (@($rules | Where-Object { $_.Profile -notmatch 'Domain|Private' }).Count -gt 0) { throw 'Firewall rule scope is broader than Domain/Private.' }
        Record "$Label-lan-authorized" PASS
    } else { throw "Unknown network mode $Mode" }
}

function Assert-PreUpgradeBackup {
    $dir = Join-Path $DataDir 'backups\pre-upgrade'
    if (-not (Test-Path $dir)) { throw 'Pre-upgrade backup directory was not created.' }
    $manifestFile = Get-ChildItem -LiteralPath $dir -Filter 'pre-upgrade-manifest.json' | Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if ($null -eq $manifestFile) { throw 'Pre-upgrade backup manifest is missing.' }
    $manifest = Get-Content -LiteralPath $manifestFile.FullName -Raw | ConvertFrom-Json
    $dump = Join-Path $dir ([string]$manifest.dumpFile)
    if (-not (Test-Path -LiteralPath $dump)) { throw 'Pre-upgrade dump referenced by the manifest is missing.' }
    $item = Get-Item -LiteralPath $dump
    if ($item.Length -ne [long]$manifest.dumpBytes) { throw 'Pre-upgrade dump size does not match its manifest.' }
    $actualHash = (Get-FileHash -LiteralPath $dump -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($actualHash -ne ([string]$manifest.dumpSha256).ToLowerInvariant()) { throw 'Pre-upgrade dump hash does not match its manifest.' }
    $list = & (Join-Path $AppDir 'PostgreSQL\pgsql\bin\pg_restore.exe') --list $dump
    if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace(($list | Out-String))) { throw 'Pre-upgrade backup failed pg_restore --list verification.' }
    Record 'pre-upgrade-backup' PASS $manifest.dumpFile
}

function Invoke-Install([string]$Label, [string]$Tasks = 'desktopicon', [switch]$ExpectFailure) {
    $log = Join-Path $OutputDir ($Label + '-setup.log')
    Write-Host "[START] $Label"
    $log = [System.IO.Path]::GetFullPath($log)
    $started = Get-Date
    $proc = Start-Process -FilePath $Installer -ArgumentList @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/NOCANCEL', '/SP-', "/LOG=`"$log`"", ('/TASKS="' + $Tasks + '"')) -PassThru
    $deadline = (Get-Date).AddMinutes(10)

    while (-not $proc.WaitForExit(15000)) {
        Write-Host "[RUNNING] $Label PID=$($proc.Id)"
        if ((Get-Date) -ge $deadline) {
            & taskkill.exe /PID $proc.Id /T /F | Out-Null
            throw "$Label timed out after 10 minutes. See $log"
        }
    }
    $proc.Refresh()
    Write-Host "[EXIT] $Label code=$($proc.ExitCode)"
    if ($ExpectFailure) {
        if ($proc.ExitCode -eq 0) { throw "$Label succeeded but a failure was required." }
        $installLog = Get-ChildItem -LiteralPath (Join-Path $DataDir 'logs') -Filter 'install-*.log' -ErrorAction SilentlyContinue |
            Where-Object { $_.LastWriteTime -ge $started.AddSeconds(-10) } |
            Sort-Object LastWriteTime -Descending | Select-Object -First 1
        if ($null -eq $installLog) { throw "$Label did not write an installer log." }
        Record $Label PASS "expected exit $($proc.ExitCode)"
        return $installLog.FullName
    }
    if ($proc.ExitCode -ne 0) { throw "$Label installer exit code $($proc.ExitCode). Setup log: $log" }
    Record $Label PASS "exit 0"
}

function Test-Application([string]$Label) {
    Assert-Services
    $port = Get-AppPort
    Wait-Health $port
    $root = Invoke-WebRequest -Uri "http://127.0.0.1:$port/" -UseBasicParsing -TimeoutSec 10 -ErrorAction Stop
    if ($root.StatusCode -ne 200) { throw 'Frontend did not return HTTP 200.' }
    $onboarding = Invoke-WebRequest -Uri "http://127.0.0.1:$port/onboarding" -UseBasicParsing -TimeoutSec 10 -ErrorAction Stop
    if ($onboarding.StatusCode -ne 200) { throw 'Activation screen did not return HTTP 200.' }
    Record "$Label-services" PASS
    Record "$Label-health" PASS
    Record "$Label-frontend" PASS
    Record "$Label-activation-screen" PASS
}

function Assert-Shortcuts {
    $desktopLink = Get-ChildItem -Path (Join-Path $env:PUBLIC 'Desktop') -Filter 'Attendance System*' -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($null -eq $desktopLink) { throw 'Desktop shortcut was not created.' }
    if (Get-ChildItem -Path (Join-Path $env:PUBLIC 'Desktop') -Filter 'AttendanceSystem*.exe' -ErrorAction SilentlyContinue) { throw 'Application binaries were placed on the desktop.' }
    $startMenu = Join-Path $env:ProgramData 'Microsoft\Windows\Start Menu\Programs\Attendance System'
    $startLink = Get-ChildItem -Path $startMenu -Filter 'Attendance System*' -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($null -eq $startLink) { throw 'Start Menu shortcut was not created.' }
    Record 'shortcuts' PASS
}

function Set-TestOwnerHash {
    if ([string]::IsNullOrWhiteSpace($env:TEST_OWNER_CREDENTIAL) -or [string]::IsNullOrWhiteSpace($env:TEST_OWNER_CREDENTIAL_HASH)) {
        throw 'BLOCKED: TEST_OWNER_CREDENTIAL and TEST_OWNER_CREDENTIAL_HASH secrets are required. Never use the production owner credential.'
    }
    if ($env:TEST_OWNER_CREDENTIAL_HASH.Trim() -notmatch '^\$2[aby]\$[0-9]{2}\$[./A-Za-z0-9]{53}$') { throw 'TEST_OWNER_CREDENTIAL_HASH is not a BCrypt hash.' }
    $path = Join-Path $DataDir 'secrets\owner-credential.hash'
    Set-Content -LiteralPath $path -Value $env:TEST_OWNER_CREDENTIAL_HASH.Trim() -Encoding ASCII -NoNewline
    & icacls.exe $path /inheritance:r /grant:r '*S-1-5-18:F' '*S-1-5-32-544:F' '*S-1-5-19:R' | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'Could not protect the test activation hash.' }
    Restart-Service -Name 'AttendanceSystemApi' -Force -ErrorAction Stop
    Wait-Health (Get-AppPort)
}

function Invoke-Activation([int]$Port) {
    Write-Host '[START] Owner activation'

    $base = "http://127.0.0.1:$Port/api/v1/public/onboarding"
    $credential = $env:TEST_OWNER_CREDENTIAL
    $bytes = [System.Text.Encoding]::UTF8.GetByteCount($credential)

    if ($bytes -lt 24 -or $bytes -gt 72) {
        throw 'Test credential has invalid UTF-8 byte length.'
    }

    if ($credential -ne $credential.Trim()) {
        throw 'Test credential contains leading or trailing whitespace.'
    }

    $info = Invoke-RestMethod -Uri $base -TimeoutSec 20

    Write-Host "[CHECK] Owner configured: $($info.ownerCredentialConfigured)"
    Write-Host "[CHECK] Subscription active: $($info.subscriptionActive)"
    Write-Host "[CHECK] Administrator exists: $($info.adminExists)"

    if (-not $info.ownerCredentialConfigured) {
        throw 'API cannot locate the owner credential configuration.'
    }

    if ($info.subscriptionActive -or $info.adminExists) {
        throw 'Fresh installation has unexpected onboarding state.'
    }

    $body = @{
        credential = $credential
        requestId = [Guid]::NewGuid().ToString()
    } | ConvertTo-Json -Compress

    $response = Invoke-WebRequest `
        -Uri "$base/activate" `
        -Method Post `
        -ContentType 'application/json' `
        -Body $body `
        -TimeoutSec 20 `
        -SkipHttpErrorCheck

    $status = [int]$response.StatusCode

    Write-Host "[CHECK] Activation HTTP status: $status"

    if ($status -ne 200) {
        $category = 'Unclassified API error'

        try {
            $problem = $response.Content | ConvertFrom-Json

            if ($problem.title -eq 'Activation failed') {
                $category = 'Credential verification rejected'
            } elseif ($problem.title -eq 'Owner activation is not configured') {
                $category = 'Owner credential configuration unavailable'
            } elseif ($problem.title -eq 'System clock problem') {
                $category = 'System clock rollback'
            } elseif ($null -ne $problem.PSObject.Properties['errors']) {
                $category = 'API request validation failed'
            }
        } catch {
            $category = 'Unexpected API response format'
        }

        throw "Activation failed: HTTP $status; category=$category"
    }

    $result = $response.Content | ConvertFrom-Json

    if (-not $result.subscriptionActive -or -not $result.signupAllowed) {
        throw 'Activation returned success but onboarding state is invalid.'
    }

    Record 'activation' PASS
}

function Assert-LicenseState([string]$Label, [int]$Port) {
    $info = Invoke-RestMethod -Uri ("http://127.0.0.1:$Port/api/v1/public/onboarding") -TimeoutSec 20
    if (-not $info.ownerCredentialConfigured -or -not $info.subscriptionActive -or -not $info.adminExists) {
        throw "Activation, subscription and administrator state were not preserved by $Label."
    }
    Record "$Label-license-preserved" PASS
}

function Invoke-AdminSignupAndLogin([int]$Port) {
    $body = @{ fullName = 'Acceptance Administrator'; username = $script:AdminUser; password = $script:AdminPassword } | ConvertTo-Json
    $created = Invoke-RestMethod -Uri "http://127.0.0.1:$Port/api/v1/public/onboarding/administrator" -Method Post -ContentType 'application/json' -Body $body -TimeoutSec 20 -ErrorAction Stop
    if ([string]::IsNullOrWhiteSpace([string]$created.token)) { throw 'Initial administrator signup did not return a session.' }
    $loginBody = @{ username = $script:AdminUser; password = $script:AdminPassword } | ConvertTo-Json
    $login = Invoke-RestMethod -Uri "http://127.0.0.1:$Port/api/v1/auth/login" -Method Post -ContentType 'application/json' -Body $loginBody -TimeoutSec 20 -ErrorAction Stop
    if ([string]::IsNullOrWhiteSpace([string]$login.token)) { throw 'Administrator login did not return a token.' }
    $script:Token = [string]$login.token
    Record 'admin-signup-login' PASS
}

function Assert-Database([string]$Label) {
    $c = Get-Connection
    $Port = [int]$c.Port
    $migrations = Invoke-TestPsql $c.Database 'SELECT COUNT(*) FROM "__EFMigrationsHistory";' $c.User $c.Password $Port
    $count = [int](($migrations -split "`r?`n")[-1].Trim())
    if ($count -lt 10) { throw "Expected at least 10 migrations; found $count." }
    if ($Label -eq 'fresh') {
        $script:DatabaseMarker = [Guid]::NewGuid().ToString('N')
        $sql = "CREATE TABLE acceptance_marker (id integer primary key, note text); INSERT INTO acceptance_marker (id, note) VALUES (1, '$script:DatabaseMarker');"
        Invoke-TestPsql $c.Database $sql $c.User $c.Password $Port | Out-Null
    }
    $marker = Invoke-TestPsql $c.Database 'SELECT note FROM acceptance_marker WHERE id = 1;' $c.User $c.Password $Port
    if ($marker.Trim() -ne $script:DatabaseMarker) {
        throw 'Original database marker was not preserved.'
    }
    Record "$Label-migrations" PASS "$count migrations"
    Record "$Label-database" PASS
}

function Cleanup-TestEnvironment {
    foreach ($name in @('AttendanceSystemApi', 'AttendanceSystemWorker', 'AttendanceSystemPostgres')) {
        $svc = Get-Service -Name $name -ErrorAction SilentlyContinue
        if ($null -ne $svc) { Stop-Service -Name $name -Force -ErrorAction SilentlyContinue; Start-Sleep -Seconds 2; & sc.exe delete $name | Out-Null }
    }
    Get-NetFirewallRule -ErrorAction SilentlyContinue | Where-Object { $_.DisplayName -like 'Attendance System API*' } | Remove-NetFirewallRule -ErrorAction SilentlyContinue
    Remove-Item -LiteralPath $AppDir -Recurse -Force -ErrorAction SilentlyContinue
    Remove-Item -LiteralPath $DataDir -Recurse -Force -ErrorAction SilentlyContinue
}

$exitCode = 0
try {
    New-Item -ItemType Directory -Force -Path $OutputDir | Out-Null
    Write-Host ("Acceptance OS: " + (Get-CimInstance Win32_OperatingSystem).Caption + " build " + (Get-CimInstance Win32_OperatingSystem).BuildNumber)
    if ($env:GITHUB_ACTIONS -ne 'true') {
        throw 'Acceptance cleanup is restricted to GitHub Actions.'
    }
    Write-Host '[START] Test environment cleanup'
    Cleanup-TestEnvironment
    Write-Host '[DONE] Test environment cleanup'
    Invoke-Install 'fresh-install'
    Test-Application 'fresh'
    Assert-Shortcuts
    Assert-NetworkMode 'fresh' 'localhost'
    Assert-Database 'fresh'
    $port = Get-AppPort
    Set-TestOwnerHash
    Invoke-Activation $port
    Invoke-AdminSignupAndLogin $port

    $photoMarker = Join-Path $DataDir 'employee_photos\acceptance-photo-marker.txt'
    $snapshotMarker = Join-Path $DataDir 'attendance_snapshots\acceptance-snapshot-marker.txt'
    Set-Content -LiteralPath $photoMarker -Value 'preserve-me' -Encoding ASCII
    Set-Content -LiteralPath $snapshotMarker -Value 'preserve-me' -Encoding ASCII

    Invoke-Install 'repair-install' 'desktopicon,firewall'
    Test-Application 'repair'
    Assert-NetworkMode 'repair' 'lan'
    Assert-Database 'repair'
    Assert-PreUpgradeBackup
    $port = Get-AppPort
    $loginBody = @{ username = $script:AdminUser; password = $script:AdminPassword } | ConvertTo-Json
    $login = Invoke-RestMethod -Uri "http://127.0.0.1:$port/api/v1/auth/login" -Method Post -ContentType 'application/json' -Body $loginBody -TimeoutSec 20 -ErrorAction Stop
    if ([string]::IsNullOrWhiteSpace([string]$login.token)) { throw 'Activation/admin state was not preserved by repair.' }
    Assert-LicenseState 'repair' $port
    if ((Get-Content -LiteralPath $photoMarker -Raw).Trim() -ne 'preserve-me') { throw 'Repair did not preserve the employee photo storage marker.' }
    Record 'repair-preserves-activation-and-admin' PASS

    Invoke-Install 'repair-install-repeat' 'desktopicon,firewall'
    Test-Application 'repair-repeat'
    Assert-NetworkMode 'repair-repeat' 'lan'
    Assert-Database 'repair-repeat'
    Assert-PreUpgradeBackup
    Assert-LicenseState 'repair-repeat' (Get-AppPort)
    if ((Get-Content -LiteralPath $photoMarker -Raw).Trim() -ne 'preserve-me') { throw 'Repeated repair did not preserve the employee photo storage marker.' }
    Record 'repair-repeat-preserves-data-and-license' PASS

    # A failed pre-upgrade backup must stop the run before the migration stage.
    $backupDir = Join-Path $DataDir 'backups\pre-upgrade'
    $savedBackupDir = Join-Path $DataDir ('backups\acceptance-pre-upgrade-' + [Guid]::NewGuid().ToString('N'))
    Move-Item -LiteralPath $backupDir -Destination $savedBackupDir -Force
    try {
        Set-Content -LiteralPath $backupDir -Value 'acceptance backup failure' -Encoding ASCII
        $failureLog = Invoke-Install 'backup-failure-install' 'desktopicon' -ExpectFailure
        $failureText = Get-Content -LiteralPath $failureLog -Raw
        if ($failureText -notmatch '\[pre-upgrade-backup\] ERROR') { throw 'The pre-upgrade backup failure was not reported by the installer.' }
        if ($failureText -match 'Stage started: database-migrations') { throw 'Database migrations started after a pre-upgrade backup failure.' }
        if ($failureText -notmatch 'The pre-upgrade backup path is not a directory') {
            throw 'Installer did not explicitly reject the invalid backup path.'
        }
        if ($failureText -match 'pre-upgrade-pg-dump') {
            throw 'Database backup was attempted after an invalid backup path was detected.'
        }
        Record 'backup-failure-rejects-invalid-path' PASS
        Record 'backup-failure-blocks-migrations' PASS
    } finally {
        Write-Host '[START] Restore pre-upgrade backup directory'

        if (-not [System.IO.Directory]::Exists($savedBackupDir)) {
            throw "Saved backup directory is missing: $savedBackupDir"
        }

        if (Test-Path -LiteralPath $backupDir -ErrorAction Stop) {
            $obstruction = Get-Item -LiteralPath $backupDir -Force -ErrorAction Stop

            if ($obstruction.Attributes -band [System.IO.FileAttributes]::ReparsePoint) {
                throw "Unexpected reparse point at $backupDir. Original backups retained at $savedBackupDir"
            }

            if ($obstruction.PSIsContainer) {
                throw "Unexpected directory at $backupDir. Original backups retained at $savedBackupDir"
            }

            $marker = [System.IO.File]::ReadAllText($backupDir).Trim()

            if ($marker -ne 'acceptance backup failure') {
                throw "Unexpected file at $backupDir. Original backups retained at $savedBackupDir"
            }

            [System.IO.File]::Delete($backupDir)
        }

        if (Test-Path -LiteralPath $backupDir -ErrorAction Stop) {
            throw "Backup path remains occupied. Original backups retained at $savedBackupDir"
        }

        [System.IO.Directory]::Move($savedBackupDir, $backupDir)

        if (-not [System.IO.Directory]::Exists($backupDir)) {
            throw 'Pre-upgrade backup directory restoration failed.'
        }

        Assert-PreUpgradeBackup
        Record 'backup-failure-cleanup-restored' PASS
    }

    # Controlled interrupted-configuration recovery: preserve the protected database password/state but remove the
    # master config, then let the installer rebuild it without changing roles, passwords or customer data.
    Stop-Service -Name 'AttendanceSystemApi' -Force -ErrorAction Stop
    Stop-Service -Name 'AttendanceSystemWorker' -Force -ErrorAction Stop
    $configPath = Join-Path $DataDir 'config\appsettings.Production.json'
    Move-Item -LiteralPath $configPath -Destination ($configPath + '.removed-for-recovery-test') -Force
    Invoke-Install 'recovery-install' 'desktopicon,firewall'
    Test-Application 'recovery'
    Assert-Database 'recovery'
    $port = Get-AppPort
    $login = Invoke-RestMethod -Uri "http://127.0.0.1:$port/api/v1/auth/login" -Method Post -ContentType 'application/json' -Body $loginBody -TimeoutSec 20 -ErrorAction Stop
    if ([string]::IsNullOrWhiteSpace([string]$login.token)) { throw 'Recovery did not preserve activation/admin state.' }
    Record 'recovery-preserves-data' PASS

    $uninstaller = Join-Path $AppDir 'unins000.exe'
    if (-not (Test-Path $uninstaller)) { throw 'Uninstaller is missing.' }
    Write-Host '[START] Uninstall'
    $un = Start-Process -FilePath $uninstaller -ArgumentList @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART') -PassThru
    $deadline = (Get-Date).AddMinutes(5)
    while (-not $un.WaitForExit(15000)) {
        Write-Host "[RUNNING] Uninstall PID=$($un.Id)"
        if ((Get-Date) -ge $deadline) {
            & taskkill.exe /PID $un.Id /T /F | Out-Null
            throw 'Uninstall timed out after 5 minutes.'
        }
    }
    $un.Refresh()
    if ($un.ExitCode -ne 0) { throw "Uninstaller exit code $($un.ExitCode)." }
    foreach ($name in @('AttendanceSystemApi', 'AttendanceSystemWorker', 'AttendanceSystemPostgres')) {
        if ($null -ne (Get-Service -Name $name -ErrorAction SilentlyContinue)) { throw "Service $name was not removed by uninstall." }
    }
    if (-not (Test-Path (Join-Path $DataDir 'PostgreSQL\data\PG_VERSION'))) { throw 'Uninstall removed the PostgreSQL data directory.' }
    if (-not (Test-Path (Join-Path $DataDir 'config\appsettings.Production.json'))) { throw 'Uninstall removed protected customer configuration.' }
    if (-not (Test-Path (Join-Path $DataDir 'secrets\owner-credential.hash'))) { throw 'Uninstall removed activation state.' }
    if (-not (Test-Path $photoMarker)) { throw 'Uninstall removed an employee photo storage marker.' }
    if (-not (Test-Path $snapshotMarker)) { throw 'Uninstall removed an attendance snapshot storage marker.' }
    if (-not (Test-Path (Join-Path $DataDir 'backups\pre-upgrade'))) { throw 'Uninstall removed pre-upgrade backups.' }
    Record 'uninstall-preserves-data' PASS
    Record 'acceptance' PASS
} catch {
    $exitCode = 1
    Record 'acceptance' FAIL ([string]$_.Exception.Message)
    $diag = Join-Path $DataDir 'logs'
    if (Test-Path $diag) { Copy-Item -Path (Join-Path $diag '*.zip') -Destination $OutputDir -ErrorAction SilentlyContinue }
} finally {
    $os = Get-CimInstance Win32_OperatingSystem
    $report = [pscustomobject]@{
        runner = $env:RUNNER_NAME; image = $env:ImageOS; os = $os.Caption; build = [string]$os.BuildNumber;
        started = $true; results = $script:Results; completedAt = (Get-Date).ToString('o')
    }
    $report | ConvertTo-Json -Depth 5 | Set-Content -Path (Join-Path $OutputDir 'windows-acceptance.json') -Encoding UTF8
}
exit $exitCode
