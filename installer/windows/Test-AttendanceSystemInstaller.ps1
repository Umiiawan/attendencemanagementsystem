# Windows acceptance test. Runs on a disposable GitHub Windows Server runner as Administrator.
# It never uses the production owner credential; TEST_OWNER_CREDENTIAL and TEST_OWNER_CREDENTIAL_HASH must be
# isolated test secrets. No credential, password or token is written to the report.
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string]$Installer,
    [string]$AppDir = (Join-Path $env:ProgramFiles 'AttendanceSystem'),
    [string]$DataDir = 'C:\ProgramData\AttendanceSystem',
    [string]$OutputDir = 'release\acceptance',
    [string]$ManualOwnerSetupExe = '',
    [switch]$ConfirmDisposableVm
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

function Get-FileFingerprint([string]$Path) {
    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) { throw "Required file is missing: $Path" }
    return Get-Sha256 -Path $Path
}

function Assert-FilesUnchanged([hashtable]$Expected, [string]$Label) {
    foreach ($path in $Expected.Keys) {
        if ((Get-FileFingerprint $path) -ne $Expected[$path]) { throw "$Label file changed unexpectedly: $path" }
    }
}

function Get-AttendanceServiceSnapshot {
    $result = @()
    foreach ($name in @('AttendanceSystemApi', 'AttendanceSystemWorker', 'AttendanceSystemPostgres')) {
        $service = Get-Service -Name $name -ErrorAction SilentlyContinue
        if ($null -eq $service) {
            $result += [pscustomobject]@{
                Name = $name; Exists = $false; Status = 'Absent'; StartType = ''; DisplayName = ''
                PathName = ''; StartName = ''; DependsOn = @()
            }
            continue
        }
        $cim = Get-CimInstance -ClassName Win32_Service -Filter ("Name='" + $name + "'") -ErrorAction Stop
        if ($null -eq $cim) { throw "Service $name is registered but its configuration could not be read." }
        $result += [pscustomobject]@{
            Name = $name
            Exists = $true
            Status = [string]$service.Status
            StartType = [string]$service.StartType
            DisplayName = [string]$service.DisplayName
            PathName = [string]$cim.PathName
            StartName = [string]$cim.StartName
            DependsOn = @($service.ServicesDependedOn | ForEach-Object { $_.Name } | Sort-Object)
        }
    }
    return $result
}

function Get-InstallerOwnedServiceNames {
    return @(Get-CimInstance -ClassName Win32_Service -ErrorAction Stop |
        Where-Object { $_.PathName -and ([string]$_.PathName).IndexOf($AppDir, [System.StringComparison]::OrdinalIgnoreCase) -ge 0 } |
        ForEach-Object { $_.Name } | Sort-Object)
}

function Get-AttendanceServiceStateSnapshot {
    return [pscustomobject]@{
        Services = @(Get-AttendanceServiceSnapshot)
        OwnedServiceNames = @(Get-InstallerOwnedServiceNames)
    }
}

function Assert-AttendanceServiceStatePreserved($Before, $After, [string]$Label) {
    $expectedNames = @('AttendanceSystemApi', 'AttendanceSystemWorker', 'AttendanceSystemPostgres')
    foreach ($name in $expectedNames) {
        $beforeService = @($Before.Services | Where-Object { $_.Name -eq $name })[0]
        $afterService = @($After.Services | Where-Object { $_.Name -eq $name })[0]
        if ($null -eq $beforeService -or -not $beforeService.Exists) { throw "$Label expected service $name to exist before the operation." }
        if ($null -eq $afterService -or -not $afterService.Exists) { throw "$Label removed the existing service registration: $name" }
        foreach ($property in @('StartType', 'DisplayName', 'PathName', 'StartName')) {
            if ([string]$beforeService.$property -ne [string]$afterService.$property) { throw "$Label changed $property for service $name." }
        }
        if ((@($beforeService.DependsOn) -join ',') -ne (@($afterService.DependsOn) -join ',')) { throw "$Label changed dependencies for service $name." }
    }
    if ((@($Before.OwnedServiceNames) -join ',') -ne (@($After.OwnedServiceNames) -join ',')) {
        throw "$Label created or removed an unexpected installer-owned service registration."
    }
}

function Get-SafeConfigurationValue($Object, [string]$Name) {
    if ($null -eq $Object -or $null -eq $Object.PSObject.Properties[$Name]) { return '' }
    return [string]$Object.$Name
}

function Get-ConfigurationSnapshot {
    $configPath = Join-Path $DataDir 'config\appsettings.Production.json'
    if (-not (Test-Path -LiteralPath $configPath)) { throw 'Protected application configuration is missing.' }
    $config = Get-Content -LiteralPath $configPath -Raw | ConvertFrom-Json
    $connectionString = Get-SafeConfigurationValue $config.ConnectionStrings 'Default'
    if ([string]::IsNullOrWhiteSpace($connectionString)) { throw 'ConnectionStrings.Default is empty.' }
    $builder = New-Object System.Data.Common.DbConnectionStringBuilder
    $builder.set_ConnectionString($connectionString)
    $vendor = ''
    if ($null -ne $config.PSObject.Properties['Vendor'] -and $null -ne $config.Vendor) {
        $vendor = $config.Vendor | ConvertTo-Json -Depth 10 -Compress
    }
    return [pscustomobject]@{
        dbHost = [string]$builder['Host']
        dbPort = [string]$builder['Port']
        dbDatabase = [string]$builder['Database']
        dbUsername = [string]$builder['Username']
        dbPassword = [string]$builder['Password']
        jwtKey = Get-SafeConfigurationValue $config.Jwt 'Key'
        apiUrl = Get-SafeConfigurationValue $config 'ASPNETCORE_URLS'
        ownerCredentialHashPath = Get-SafeConfigurationValue $config.License 'OwnerCredentialHashPath'
        licensePublicKey = Get-SafeConfigurationValue $config.License 'PublicKeyPem'
        licenseProductName = Get-SafeConfigurationValue $config.License 'ProductName'
        licenseWarningDays = Get-SafeConfigurationValue $config.License 'WarningDays'
        licenseGraceDays = Get-SafeConfigurationValue $config.License 'GraceDays'
        licenseHardwareId = Get-SafeConfigurationValue $config.License 'HardwareId'
        licenseAllowRemoteSignup = Get-SafeConfigurationValue $config.License 'AllowRemoteSignup'
        vendor = $vendor
        deviceCredentialKeyPath = Get-SafeConfigurationValue $config.Security 'DeviceCredentialKeyPath'
        employeePhotoPath = Get-SafeConfigurationValue $config.EmployeePhotoStorage 'Path'
        attendanceSnapshotPath = Get-SafeConfigurationValue $config.AttendanceSnapshotStorage 'Path'
    }
}

function Assert-ConfigurationSnapshotEqual($Before, $After, [string]$Label) {
    $beforeJson = $Before | ConvertTo-Json -Depth 8 -Compress
    $afterJson = $After | ConvertTo-Json -Depth 8 -Compress
    if ($beforeJson -ne $afterJson) { throw "$Label changed installer-managed configuration values." }
}

function Get-SecretFingerprints {
    $result = @{}
    foreach ($name in @('database-password.txt', 'jwt.key', 'device-credentials.key', 'owner-credential.hash', 'postgres-superuser.txt', 'backup-encryption.key')) {
        $result[$name] = Get-FileFingerprint (Join-Path $DataDir ('secrets\' + $name))
    }
    return $result
}

function Assert-SecretFingerprintsEqual([hashtable]$Before, [string]$Label) {
    foreach ($name in $Before.Keys) {
        $path = Join-Path $DataDir ('secrets\' + $name)
        if ((Get-FileFingerprint $path) -ne $Before[$name]) { throw "$Label changed protected credential material: $name" }
    }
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
    if (-not $manifest.encrypted -or -not $dump.EndsWith('.dump.enc')) { throw 'Upgrade backup is not encrypted.' }
    $env:Backup__EncryptionKeyPath = Join-Path $DataDir 'secrets\backup-encryption.key'
    try {
        & (Join-Path $AppDir 'Setup\AttendanceSystem.Setup.exe') verify-upgrade-backup $dump
        if ($LASTEXITCODE -ne 0) { throw 'Encrypted upgrade backup authentication failed.' }
    } finally { Remove-Item Env:Backup__EncryptionKeyPath -ErrorAction SilentlyContinue }
    Record 'pre-upgrade-backup' PASS $manifest.dumpFile
    return [pscustomobject]@{
        ManifestPath = $manifestFile.FullName
        DumpPath = $dump
        DumpSha256 = ([string]$manifest.dumpSha256).ToLowerInvariant()
        DumpBytes = [long]$manifest.dumpBytes
    }
}

function Get-LatestInstallLog([datetime]$Since) {
    $installLog = Get-ChildItem -LiteralPath (Join-Path $DataDir 'logs') -Filter 'install-*.log' -ErrorAction SilentlyContinue |
        Where-Object { $_.LastWriteTime -ge $Since.AddSeconds(-10) } |
        Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if ($null -eq $installLog) { throw 'Installer did not write an install log.' }
    return $installLog.FullName
}

function Invoke-Install([string]$Label, [string]$Tasks = '', [switch]$ExpectFailure) {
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
        $installLog = Get-LatestInstallLog $started
        Record $Label PASS "expected exit $($proc.ExitCode)"
        return $installLog
    }
    if ($proc.ExitCode -ne 0) { throw "$Label installer exit code $($proc.ExitCode). Setup log: $log" }
    Record $Label PASS "exit 0"
    return (Get-LatestInstallLog $started)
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
    $desktopDir = Join-Path $env:PUBLIC 'Desktop'
    $desktopLinks = @(Get-ChildItem -Path $desktopDir -Filter 'AAA Attendance*.lnk' -ErrorAction SilentlyContinue)
    if ($desktopLinks.Count -ne 1) { throw 'Expected exactly one AAA Attendance desktop shortcut.' }
    if (Get-ChildItem -Path $desktopDir -Filter 'Attendance System*.lnk' -ErrorAction SilentlyContinue) { throw 'A legacy desktop shortcut was left behind.' }
    if (Get-ChildItem -Path $desktopDir -Filter 'AttendanceSystem*.exe' -ErrorAction SilentlyContinue) { throw 'Application binaries were placed on the desktop.' }
    $startMenu = Join-Path $env:ProgramData 'Microsoft\Windows\Start Menu\Programs\AAA Attendance'
    $startLinks = @(Get-ChildItem -Path $startMenu -Filter 'AAA Attendance*.lnk' -ErrorAction SilentlyContinue)
    if ($startLinks.Count -ne 1) { throw 'Expected exactly one AAA Attendance Start Menu shortcut.' }
    if (-not (Test-Path -LiteralPath (Join-Path $AppDir 'Installer\Launch-AttendanceSystem.ps1'))) { throw 'Installed one-click launcher is missing.' }
    if (-not (Test-Path -LiteralPath (Join-Path $AppDir 'Branding\aaa-logo.ico'))) { throw 'Installed AAA icon is missing.' }
    $shell = New-Object -ComObject WScript.Shell
    foreach ($link in @($desktopLinks[0], $startLinks[0])) {
        $shortcut = $shell.CreateShortcut($link.FullName)
        if ((Split-Path -Leaf $shortcut.TargetPath) -ne 'powershell.exe') { throw 'Shortcut does not target the installed launcher through Windows PowerShell.' }
        if ($shortcut.Arguments -notmatch 'Launch-AttendanceSystem\.ps1' -or $shortcut.Arguments -notmatch 'install-url\.txt') { throw 'Shortcut arguments do not invoke the installed launcher and its configuration file.' }
        if ($shortcut.WorkingDirectory -ne $AppDir) { throw 'Shortcut working directory is not the installed application directory.' }
        if ($shortcut.IconLocation -notmatch 'Branding\\aaa-logo\.ico') { throw 'Shortcut does not use the original AAA icon.' }
    }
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
    if (-not $ConfirmDisposableVm -or $env:GITHUB_ACTIONS -eq 'true' -or [Console]::IsInputRedirected -or
        [string]::IsNullOrWhiteSpace($ManualOwnerSetupExe) -or -not (Test-Path -LiteralPath $ManualOwnerSetupExe -PathType Leaf)) {
        throw 'BLOCKED: H13 acceptance requires an explicitly confirmed disposable Windows VM and interactive vendor-only Setup executable. No cleanup performed.'
    }
    $ManualOwnerSetupExe = [System.IO.Path]::GetFullPath($ManualOwnerSetupExe)
    if ($AppDir -ne (Join-Path $env:ProgramFiles 'AttendanceSystem') -or $DataDir -ne (Join-Path $env:ProgramData 'AttendanceSystem')) { throw 'Acceptance cleanup requires the exact default disposable VM paths.' }
    Write-Host '[START] Test environment cleanup'
    Cleanup-TestEnvironment
    Write-Host '[DONE] Test environment cleanup'
    $null = Invoke-Install 'fresh-install'
    Test-Application 'fresh'
    Assert-Shortcuts
    Assert-NetworkMode 'fresh' 'localhost'
    Assert-Database 'fresh'
    $port = Get-AppPort
    Set-TestOwnerHash
    # Preserve H12 owner-only interactive enrollment; synthetic credential only.
    Stop-Service AttendanceSystemWorker -ErrorAction Stop
    Stop-Service AttendanceSystemApi -ErrorAction Stop
    Push-Location (Join-Path $DataDir 'config')
    $oldEnvironment = $env:DOTNET_ENVIRONMENT
    try {
        $env:DOTNET_ENVIRONMENT = 'Production'
        & $ManualOwnerSetupExe license-integrity enroll --confirm-reviewed-claims
        if ($LASTEXITCODE -ne 0) { throw 'Manual test owner enrollment failed.' }
    } finally {
        Pop-Location
        $env:DOTNET_ENVIRONMENT = $oldEnvironment
    }
    Start-Service AttendanceSystemApi -ErrorAction Stop
    Start-Service AttendanceSystemWorker -ErrorAction Stop
    Wait-Health $port
    Record 'manual-owner-enrollment' PASS 'synthetic owner credential accepted'
    Invoke-Activation $port
    Invoke-AdminSignupAndLogin $port

    $photoMarker = Join-Path $DataDir 'employee_photos\acceptance-photo-marker.txt'
    $snapshotMarker = Join-Path $DataDir 'attendance_snapshots\acceptance-snapshot-marker.txt'
    Set-Content -LiteralPath $photoMarker -Value 'preserve-me' -Encoding ASCII
    Set-Content -LiteralPath $snapshotMarker -Value 'preserve-me' -Encoding ASCII

    $null = Invoke-Install 'repair-install' 'firewall'
    Test-Application 'repair'
    Assert-NetworkMode 'repair' 'lan'
    Assert-Database 'repair'
    $null = Assert-PreUpgradeBackup
    $port = Get-AppPort
    $loginBody = @{ username = $script:AdminUser; password = $script:AdminPassword } | ConvertTo-Json
    $login = Invoke-RestMethod -Uri "http://127.0.0.1:$port/api/v1/auth/login" -Method Post -ContentType 'application/json' -Body $loginBody -TimeoutSec 20 -ErrorAction Stop
    if ([string]::IsNullOrWhiteSpace([string]$login.token)) { throw 'Activation/admin state was not preserved by repair.' }
    Assert-LicenseState 'repair' $port
    if ((Get-Content -LiteralPath $photoMarker -Raw).Trim() -ne 'preserve-me') { throw 'Repair did not preserve the employee photo storage marker.' }
    Record 'repair-preserves-activation-and-admin' PASS

    $servicesBeforeRepeat = Get-AttendanceServiceStateSnapshot
    $configurationBeforeRepeat = Get-ConfigurationSnapshot
    $secretsBeforeRepeat = Get-SecretFingerprints

    $null = Invoke-Install 'repair-install-repeat' 'firewall'
    Test-Application 'repair-repeat'
    Assert-NetworkMode 'repair-repeat' 'lan'
    Assert-Database 'repair-repeat'
    $baselineBackup = Assert-PreUpgradeBackup
    Assert-LicenseState 'repair-repeat' (Get-AppPort)
    if ((Get-Content -LiteralPath $photoMarker -Raw).Trim() -ne 'preserve-me') { throw 'Repeated repair did not preserve the employee photo storage marker.' }
    if ((Get-Content -LiteralPath $snapshotMarker -Raw).Trim() -ne 'preserve-me') { throw 'Repeated repair did not preserve the attendance snapshot marker.' }
    $servicesAfterRepeat = Get-AttendanceServiceStateSnapshot
    Assert-AttendanceServiceStatePreserved $servicesBeforeRepeat $servicesAfterRepeat 'Repeated repair'
    Record 'repair-repeat-preserves-service-registrations' PASS
    $configurationAfterRepeat = Get-ConfigurationSnapshot
    Assert-ConfigurationSnapshotEqual $configurationBeforeRepeat $configurationAfterRepeat 'Repeated repair'
    Record 'repair-repeat-preserves-configuration' PASS
    Assert-SecretFingerprintsEqual $secretsBeforeRepeat 'Repeated repair'
    Record 'repair-repeat-preserves-credentials' PASS
    Record 'repair-repeat-preserves-data-and-license' PASS

    # A failed pre-upgrade backup must stop the run before the migration stage.
    $backupDir = Join-Path $DataDir 'backups\pre-upgrade'
    $savedBackupDir = Join-Path $DataDir ('backups\acceptance-pre-upgrade-' + [Guid]::NewGuid().ToString('N'))
    $servicesBeforeFailure = Get-AttendanceServiceStateSnapshot
    $secretsBeforeFailure = Get-SecretFingerprints
    $configurationFilesBeforeFailure = @{}
    $configurationFilePaths = @(
        (Join-Path $DataDir 'config\appsettings.Production.json'),
        (Join-Path $AppDir 'Api\appsettings.Production.json'),
        (Join-Path $AppDir 'Worker\appsettings.Production.json')
    )
    foreach ($configFilePath in $configurationFilePaths) {
        $configurationFilesBeforeFailure[$configFilePath] = Get-FileFingerprint $configFilePath
    }
    Move-Item -LiteralPath $backupDir -Destination $savedBackupDir -Force
    try {
        Set-Content -LiteralPath $backupDir -Value 'acceptance backup failure' -Encoding ASCII
        $failureLog = Invoke-Install 'backup-failure-install' -ExpectFailure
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
        $servicesAfterFailure = Get-AttendanceServiceStateSnapshot
        Assert-AttendanceServiceStatePreserved $servicesBeforeFailure $servicesAfterFailure 'Failed repair'
        Record 'backup-failure-preserves-service-registrations' PASS
        Assert-FilesUnchanged $configurationFilesBeforeFailure 'Failed repair'
        Record 'backup-failure-preserves-configuration' PASS
        Assert-SecretFingerprintsEqual $secretsBeforeFailure 'Failed repair'
        Record 'backup-failure-preserves-activation-material' PASS
        Assert-Database 'backup-failure'
        if ((Get-Content -LiteralPath $photoMarker -Raw).Trim() -ne 'preserve-me') { throw 'Failed repair did not preserve the employee photo storage marker.' }
        if ((Get-Content -LiteralPath $snapshotMarker -Raw).Trim() -ne 'preserve-me') { throw 'Failed repair did not preserve the attendance snapshot marker.' }
        Record 'backup-failure-preserves-data' PASS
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

        $null = Assert-PreUpgradeBackup
        if (-not (Test-Path -LiteralPath $baselineBackup.DumpPath)) { throw 'Original pre-upgrade dump was not restored.' }
        if ((Get-FileFingerprint $baselineBackup.DumpPath) -ne $baselineBackup.DumpSha256) { throw 'Original pre-upgrade dump changed during failure injection.' }
        Record 'backup-failure-cleanup-restored' PASS
    }

    # Controlled interrupted-configuration recovery: preserve the protected database password/state but remove the
    # master config, then let the installer rebuild it without changing roles, passwords or customer data.
    $servicesBeforeRecovery = Get-AttendanceServiceStateSnapshot
    $secretsBeforeRecovery = Get-SecretFingerprints
    $configurationBeforeRecovery = Get-ConfigurationSnapshot
    Stop-Service -Name 'AttendanceSystemApi' -Force -ErrorAction Stop
    Stop-Service -Name 'AttendanceSystemWorker' -Force -ErrorAction Stop
    $configPath = Join-Path $DataDir 'config\appsettings.Production.json'
    Move-Item -LiteralPath $configPath -Destination ($configPath + '.removed-for-recovery-test') -Force
    $recoveryLog = Invoke-Install 'recovery-install' 'firewall'
    Test-Application 'recovery'
    Assert-Database 'recovery'
    $port = Get-AppPort
    $login = Invoke-RestMethod -Uri "http://127.0.0.1:$port/api/v1/auth/login" -Method Post -ContentType 'application/json' -Body $loginBody -TimeoutSec 20 -ErrorAction Stop
    if ([string]::IsNullOrWhiteSpace([string]$login.token)) { throw 'Recovery did not preserve activation/admin state.' }
    Assert-LicenseState 'recovery' $port
    $servicesAfterRecovery = Get-AttendanceServiceStateSnapshot
    Assert-AttendanceServiceStatePreserved $servicesBeforeRecovery $servicesAfterRecovery 'Recovery install'
    Record 'recovery-preserves-service-registrations' PASS
    $configurationAfterRecovery = Get-ConfigurationSnapshot
    Assert-ConfigurationSnapshotEqual $configurationBeforeRecovery $configurationAfterRecovery 'Recovery install'
    Record 'recovery-preserves-configuration' PASS
    Assert-SecretFingerprintsEqual $secretsBeforeRecovery 'Recovery install'
    Record 'recovery-preserves-credentials' PASS
    if ((Get-Content -LiteralPath $photoMarker -Raw).Trim() -ne 'preserve-me') { throw 'Recovery did not preserve the employee photo storage marker.' }
    if ((Get-Content -LiteralPath $snapshotMarker -Raw).Trim() -ne 'preserve-me') { throw 'Recovery did not preserve the attendance snapshot marker.' }
    Record 'recovery-preserves-data' PASS
    $recoveryText = Get-Content -LiteralPath $recoveryLog -Raw
    if ($recoveryText -notmatch 'recovered installer-managed settings from the existing API production configuration') {
        throw 'Recovery did not use the preserved API production configuration as its trusted recovery source.'
    }
    $null = Assert-PreUpgradeBackup
    if (-not (Test-Path -LiteralPath $baselineBackup.DumpPath)) { throw 'Recovery removed the captured pre-upgrade backup.' }
    if ((Get-FileFingerprint $baselineBackup.DumpPath) -ne $baselineBackup.DumpSha256) { throw 'Recovery changed the captured pre-upgrade backup.' }
    Record 'recovery-preserves-existing-backup' PASS

    $uninstaller = Join-Path $AppDir 'unins000.exe'
    if (-not (Test-Path $uninstaller)) { throw 'Uninstaller is missing.' }
    $appFirewallRules = @(Get-NetFirewallRule -ErrorAction SilentlyContinue | Where-Object { $_.DisplayName -like 'Attendance System API*' })
    if ($appFirewallRules.Count -eq 0) { throw 'Installer-owned API firewall rule was not present before uninstall.' }
    $sentinelName = 'AttendanceSystemAcceptanceSentinel-' + [Guid]::NewGuid().ToString('N')
    New-NetFirewallRule -Name $sentinelName -DisplayName 'Acceptance Unrelated Firewall Sentinel' -Direction Inbound -Action Allow -Protocol TCP -LocalPort 65530 -Profile Private -ErrorAction Stop | Out-Null
    try {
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
        Record 'uninstall-removes-services' PASS
        if (@(Get-NetFirewallRule -ErrorAction SilentlyContinue | Where-Object { $_.DisplayName -like 'Attendance System API*' }).Count -gt 0) {
            throw 'Uninstall did not remove installer-owned API firewall rules.'
        }
        Record 'uninstall-removes-firewall-rules' PASS
        if ($null -eq (Get-NetFirewallRule -Name $sentinelName -ErrorAction SilentlyContinue)) {
            throw 'Uninstall removed an unrelated firewall rule.'
        }
        Record 'uninstall-preserves-unrelated-firewall-rules' PASS
        if (-not (Test-Path (Join-Path $DataDir 'PostgreSQL\data\PG_VERSION'))) { throw 'Uninstall removed the PostgreSQL data directory.' }
        if (-not (Test-Path (Join-Path $DataDir 'config\appsettings.Production.json'))) { throw 'Uninstall removed protected customer configuration.' }
        if (-not (Test-Path (Join-Path $DataDir 'secrets\owner-credential.hash'))) { throw 'Uninstall removed activation state.' }
        Record 'uninstall-preserves-activation' PASS
        if (-not (Test-Path $photoMarker)) { throw 'Uninstall removed an employee photo storage marker.' }
        if (-not (Test-Path $snapshotMarker)) { throw 'Uninstall removed an attendance snapshot storage marker.' }
        if (-not (Test-Path (Join-Path $DataDir 'backups\pre-upgrade'))) { throw 'Uninstall removed pre-upgrade backups.' }
        Record 'uninstall-preserves-backups' PASS
        Record 'uninstall-preserves-data' PASS
        Record 'acceptance' PASS
    } finally {
        Remove-NetFirewallRule -Name $sentinelName -ErrorAction SilentlyContinue
    }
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
