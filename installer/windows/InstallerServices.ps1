# Shared non-destructive Windows service registration helpers.
# Dot-sourced by Install-AttendanceSystem.ps1 and exercised by the retained Windows and parser tests.
# Uses only Windows PowerShell 5.1-compatible cmdlets and checks native sc.exe exit codes.
# Service executable identity is validated by parsing the Windows command line and comparing
# normalized absolute executable paths case-insensitively; expected executables must be full paths.

function Add-AttendanceCreatedService([string]$Name) {
    $variable = Get-Variable -Name CreatedServices -Scope Script -ErrorAction SilentlyContinue
    if ($null -eq $variable -or $null -eq $variable.Value) {
        $script:CreatedServices = New-Object System.Collections.Generic.List[string]
    }
    if (-not $script:CreatedServices.Contains($Name)) { $script:CreatedServices.Add($Name) }
}

function Get-AttendanceWindowsPathKey([string]$Path) {
    if ([string]::IsNullOrWhiteSpace($Path)) { return '' }
    $value = $Path.Trim()
    if ($value.IndexOf([char]0) -ge 0) { return '' }
    if ($value.StartsWith('\??\') -or $value.StartsWith('\\.\') -or $value.StartsWith('\\?\')) { return '' }
    $value = $value.Replace('/', '\')
    $root = ''
    $rest = ''
    if ($value -match '^([A-Za-z]):\\(.*)$') {
        $root = ([string]$Matches[1]).ToUpperInvariant() + ':\'
        $rest = [string]$Matches[2]
    } elseif ($value -match '^\\\\([^\\]+)\\([^\\]+)(?:\\(.*))?$') {
        $server = [string]$Matches[1]
        $share = [string]$Matches[2]
        if ($server -match '[\x00-\x1F<>:"|?*]' -or $share -match '[\x00-\x1F<>:"|?*]') { return '' }
        $rest = ''
        if ($Matches.Count -ge 4) { $rest = [string]$Matches[3] }
        $root = '\\' + $server + '\' + $share
    } else {
        return ''
    }

    $segments = New-Object System.Collections.Generic.List[string]
    foreach ($segment in @($rest -split '\\')) {
        if ($segment -eq '' -or $segment -eq '.') { continue }
        if ($segment -eq '..') {
            if ($segments.Count -eq 0) { return '' }
            $segments.RemoveAt($segments.Count - 1)
            continue
        }
        if ($segment.IndexOf(':') -ge 0) { return '' }
        if ($segment -match '[\x00-\x1F<>:"|?*]') { return '' }
        $segments.Add($segment)
    }
    if ($segments.Count -eq 0) { return $root }
    if ($root.EndsWith('\')) { return $root + ($segments -join '\') }
    return $root + '\' + ($segments -join '\')
}

function Test-AttendanceWindowsPathEqual([string]$Expected, [string]$Actual) {
    $expectedKey = Get-AttendanceWindowsPathKey $Expected
    $actualKey = Get-AttendanceWindowsPathKey $Actual
    if ([string]::IsNullOrEmpty($expectedKey) -or [string]::IsNullOrEmpty($actualKey)) { return $false }
    return [string]::Equals($expectedKey, $actualKey, [System.StringComparison]::OrdinalIgnoreCase)
}

function ConvertFrom-AttendanceWindowsCommandLineArguments([string]$Arguments) {
    if ([string]::IsNullOrEmpty($Arguments)) { return @() }
    $tokens = New-Object System.Collections.Generic.List[string]
    $current = New-Object System.Text.StringBuilder
    $inQuotes = $false
    $hasToken = $false
    $index = 0
    while ($index -lt $Arguments.Length) {
        $character = $Arguments[$index]
        if ($character -eq [char]92) {
            $slashes = 0
            while ($index -lt $Arguments.Length -and $Arguments[$index] -eq [char]92) { $slashes++; $index++ }
            if ($index -lt $Arguments.Length -and $Arguments[$index] -eq [char]34) {
                $literalSlashes = [int][Math]::Floor($slashes / 2)
                if ($literalSlashes -gt 0) { [void]$current.Append([char]92, $literalSlashes) }
                if (($slashes % 2) -eq 1) {
                    [void]$current.Append('"')
                    $index++
                    $hasToken = $true
                } else {
                    $inQuotes = -not $inQuotes
                    $index++
                    $hasToken = $true
                }
            } else {
                if ($slashes -gt 0) { [void]$current.Append([char]92, $slashes); $hasToken = $true }
            }
            continue
        }
        if ($character -eq [char]34) {
            $inQuotes = -not $inQuotes
            $hasToken = $true
            $index++
            continue
        }
        if (-not $inQuotes -and [char]::IsWhiteSpace($character)) {
            if ($hasToken) {
                $tokens.Add($current.ToString())
                [void]$current.Clear()
                $hasToken = $false
            }
            $index++
            continue
        }
        [void]$current.Append($character)
        $hasToken = $true
        $index++
    }
    if ($inQuotes) { throw 'Service command line contains an unterminated argument quote.' }
    if ($hasToken) { $tokens.Add($current.ToString()) }
    return @($tokens.ToArray())
}

function Get-AttendanceServiceCommandLine([string]$CommandLine) {
    if ([string]::IsNullOrWhiteSpace($CommandLine)) { throw 'Service command line is empty.' }
    $line = $CommandLine.Trim()
    if ($line.IndexOf([char]0) -ge 0) { throw 'Service command line contains a null character.' }
    $executable = ''
    $rest = ''
    $quoted = $false
    if ($line[0] -eq [char]34) {
        $close = $line.IndexOf([char]34, 1)
        if ($close -lt 1) { throw 'Service command line has an unterminated or empty quoted executable path.' }
        $executable = $line.Substring(1, $close - 1)
        if ([string]::IsNullOrWhiteSpace($executable)) { throw 'Service command line has an empty quoted executable path.' }
        if ($close + 1 -lt $line.Length) {
            $after = $line.Substring($close + 1)
            if (-not [char]::IsWhiteSpace($after[0])) {
                throw 'Service command line contains unexpected text immediately after the quoted executable path.'
            }
            $rest = $after.TrimStart()
        }
        $quoted = $true
    } else {
        $match = [regex]::Match($line, '^(\S+)(?:\s+(.*))?$')
        if (-not $match.Success) { throw 'Service command line is malformed.' }
        $executable = [string]$match.Groups[1].Value
        if ($executable.IndexOf([char]34) -ge 0) { throw 'Service command line has a malformed unquoted executable path.' }
        if ($executable -notmatch '\.exe$') {
            throw 'Unquoted service executable path is ambiguous or malformed. Quote paths containing spaces and use a complete .exe executable path.'
        }
        if ($match.Groups.Count -gt 2 -and $match.Groups[2].Success) { $rest = [string]$match.Groups[2].Value }
    }
    if ($executable.IndexOf([char]34) -ge 0) { throw 'Service command line has a malformed executable path.' }
    $arguments = @()
    if (-not [string]::IsNullOrWhiteSpace($rest)) { $arguments = @(ConvertFrom-AttendanceWindowsCommandLineArguments $rest) }
    return [pscustomobject]@{
        ExecutablePath = $executable
        Arguments = $arguments
        ArgumentLine = $rest
        WasQuoted = $quoted
        CommandLine = $line
    }
}

function Assert-AttendanceServiceExecutableIdentity([string]$CommandLine, [string]$ExpectedExecutable, [string]$Label = 'Service') {
    $expectedKey = Get-AttendanceWindowsPathKey $ExpectedExecutable
    if ([string]::IsNullOrEmpty($expectedKey)) { throw "$Label expected executable must be an absolute Windows path." }
    $parsed = Get-AttendanceServiceCommandLine $CommandLine
    if (-not (Test-AttendanceWindowsPathEqual $ExpectedExecutable $parsed.ExecutablePath)) {
        throw "$Label command line does not execute the expected executable."
    }
    return $parsed
}

function Assert-AttendancePostgresServiceRegistration {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)][string]$CommandLine,
        [Parameter(Mandatory = $true)][string]$ExpectedExecutable,
        [Parameter(Mandatory = $true)][string]$ExpectedDataDirectory,
        [Parameter(Mandatory = $true)][string]$ExpectedServiceName
    )

    $parsed = Assert-AttendanceServiceExecutableIdentity -CommandLine $CommandLine -ExpectedExecutable $ExpectedExecutable -Label 'PostgreSQL service'
    $arguments = @($parsed.Arguments)
    if ($arguments.Count -lt 1 -or -not [string]::Equals([string]$arguments[0], 'runservice', [System.StringComparison]::OrdinalIgnoreCase)) {
        throw 'PostgreSQL service command line is missing the runservice operation.'
    }
    $serviceName = $null
    $dataDirectory = $null
    for ($index = 1; $index -lt $arguments.Count; $index++) {
        $option = [string]$arguments[$index]
        if ($option -ieq '-N') {
            if ($null -ne $serviceName) { throw 'PostgreSQL service command line contains duplicate -N options.' }
            if ($index + 1 -ge $arguments.Count) { throw 'PostgreSQL service command line has a missing -N value.' }
            $index++; $serviceName = [string]$arguments[$index]
            if ([string]::IsNullOrWhiteSpace($serviceName)) { throw 'PostgreSQL service command line has an empty -N value.' }
        } elseif ($option -ieq '-D') {
            if ($null -ne $dataDirectory) { throw 'PostgreSQL service command line contains duplicate -D options.' }
            if ($index + 1 -ge $arguments.Count) { throw 'PostgreSQL service command line has a missing -D value.' }
            $index++; $dataDirectory = [string]$arguments[$index]
            if ([string]::IsNullOrWhiteSpace($dataDirectory)) { throw 'PostgreSQL service command line has an empty -D value.' }
        } elseif ($option -ieq '-e' -or $option -ieq '-o' -or $option -ieq '-t') {
            if ($index + 1 -ge $arguments.Count) { throw "PostgreSQL service command line has a missing $option value." }
            $index++
        } elseif ($option -ieq '-w' -or $option -ieq '-s') {
            continue
        } else {
            throw "PostgreSQL service command line contains an unexpected argument: $option"
        }
    }
    if ($null -eq $serviceName) { throw 'PostgreSQL service command line is missing -N.' }
    if (-not [string]::Equals($serviceName, $ExpectedServiceName, [System.StringComparison]::OrdinalIgnoreCase)) {
        throw 'PostgreSQL service command line references a different service name.'
    }
    if ($null -eq $dataDirectory) { throw 'PostgreSQL service command line is missing -D.' }
    if (-not (Test-AttendanceWindowsPathEqual $ExpectedDataDirectory $dataDirectory)) {
        throw 'PostgreSQL service command line references a different data directory.'
    }
    return [pscustomobject]@{
        ExecutablePath = $parsed.ExecutablePath
        ServiceName = $serviceName
        DataDirectory = $dataDirectory
        Arguments = $arguments
    }
}

function Get-AttendanceServiceAccountKey([string]$Account) {
    $value = ([string]$Account).Trim()
    if ($value -match '^(?i)(NT AUTHORITY\\)?LocalService$') { return 'localservice' }
    if ($value -match '^(?i)(NT AUTHORITY\\)?NetworkService$') { return 'networkservice' }
    if ($value -eq 'LocalSystem' -or $value -match '^(?i)(NT AUTHORITY\\)?SYSTEM$') { return 'localsystem' }
    return $value.ToLowerInvariant()
}

function Get-AttendanceServiceStatus([string]$Name) {
    $service = Get-Service -Name $Name -ErrorAction SilentlyContinue
    if ($null -eq $service) {
        return [pscustomobject]@{ Name = $Name; Exists = $false; Status = 'Absent'; StartType = '' }
    }
    return [pscustomobject]@{ Name = $Name; Exists = $true; Status = [string]$service.Status; StartType = [string]$service.StartType }
}

function Get-AttendanceServiceBaseline([string[]]$Names) {
    $result = @()
    foreach ($name in $Names) { $result += Get-AttendanceServiceStatus $name }
    return $result
}

function Get-AttendanceServiceRegistration([string]$Name) {
    $service = Get-Service -Name $Name -ErrorAction SilentlyContinue
    if ($null -eq $service) { return $null }
    $escaped = $Name.Replace("'", "''")
    $cim = Get-CimInstance -ClassName Win32_Service -Filter ("Name='" + $escaped + "'") -ErrorAction Stop
    if ($null -eq $cim) { throw "Service $Name is registered but its configuration could not be read." }
    return [pscustomobject]@{ Name = $Name; Service = $service; Cim = $cim }
}

function Invoke-AttendanceScEx([string]$Stage, [string]$Arguments) {
    $scExe = Join-Path $env:SystemRoot 'System32\sc.exe'
    $outPath = Join-Path $env:TEMP ('attendance-sc-' + [Guid]::NewGuid().ToString('N') + '.out')
    $errPath = $outPath + '.err'
    $text = ''
    try {
        $process = Start-Process -FilePath $scExe -ArgumentList $Arguments -NoNewWindow -Wait -PassThru `
            -RedirectStandardOutput $outPath -RedirectStandardError $errPath
        $code = [int]$process.ExitCode
        foreach ($path in @($outPath, $errPath)) {
            if (Test-Path -LiteralPath $path) {
                $part = [string](Get-Content -LiteralPath $path -Raw -ErrorAction SilentlyContinue)
                if (-not [string]::IsNullOrWhiteSpace($part)) { $text = $text + $part.Trim() + "`n" }
            }
        }
        Write-InstallLog ("sc.exe " + $Stage + " exit code " + $code)
        if ($code -ne 0) {
            throw ("sc.exe " + $Stage + " failed with exit code " + $code + ". " + $text.Trim())
        }
    } finally {
        Remove-Item -LiteralPath $outPath -Force -ErrorAction SilentlyContinue
        Remove-Item -LiteralPath $errPath -Force -ErrorAction SilentlyContinue
    }
}

function Ensure-AttendanceService {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)][string]$Name,
        [Parameter(Mandatory = $true)][string]$BinaryPathName,
        [Parameter(Mandatory = $true)][string]$DisplayName,
        [Parameter(Mandatory = $true)][string]$ExpectedExecutable,
        [string]$ServiceAccount = 'NT AUTHORITY\LocalService',
        [string]$FallbackAccount = 'LocalSystem',
        [string]$Dependency = '',
        [switch]$ConfigureRecoveryPolicy,
        [string[]]$EnvironmentVariables = @()
    )

    if ([string]::IsNullOrWhiteSpace($Name)) { throw 'Service name is required.' }
    if ([string]::IsNullOrWhiteSpace($BinaryPathName)) { throw "Binary path is required for service $Name." }
    if ([string]::IsNullOrWhiteSpace($ExpectedExecutable)) { throw "Expected executable is required for service $Name." }

    $expectedExecutableKey = Get-AttendanceWindowsPathKey $ExpectedExecutable
    if ([string]::IsNullOrEmpty($expectedExecutableKey)) { throw "Expected executable for service $Name must be an absolute Windows path." }

    try {
        $null = Assert-AttendanceServiceExecutableIdentity -CommandLine $BinaryPathName -ExpectedExecutable $ExpectedExecutable -Label "Desired service $Name"
    } catch {
        throw "Refusing to create or configure service $Name because the desired binary path is invalid or does not execute the expected executable. $($_.Exception.Message)"
    }

    $created = $false
    $service = Get-Service -Name $Name -ErrorAction SilentlyContinue
    if ($null -eq $service) {
        Write-InstallLog "Creating service $Name"
        New-Service -Name $Name -BinaryPathName $BinaryPathName -DisplayName $DisplayName -StartupType Automatic | Out-Null
        $created = $true
        Add-AttendanceCreatedService $Name
    } else {
        Write-InstallLog "Reusing existing service $Name"
    }

    $registration = Get-AttendanceServiceRegistration $Name
    if ($null -eq $registration) { throw "Service $Name could not be registered." }

    $currentPath = [string]$registration.Cim.PathName
    try {
        $null = Assert-AttendanceServiceExecutableIdentity -CommandLine $currentPath -ExpectedExecutable $ExpectedExecutable -Label "Service $Name"
    } catch {
        throw "Service $Name has an unexpected or malformed executable registration. The installer will not overwrite an unrelated service. $($_.Exception.Message)"
    }

    $escapedBinary = $BinaryPathName.Replace('"', '\"')
    $escapedDisplay = $DisplayName.Replace('"', '\"')
    $configArguments = 'config "' + $Name + '" binPath= "' + $escapedBinary + '" start= auto DisplayName= "' + $escapedDisplay + '"'
    Invoke-AttendanceScEx ("service-$Name-config") $configArguments

    $accountApplied = $false
    try {
        Invoke-AttendanceScEx ("service-$Name-account") ('config "' + $Name + '" obj= "' + $ServiceAccount + '"')
        $accountApplied = $true
    } catch {
        if ([string]::IsNullOrWhiteSpace($FallbackAccount)) { throw }
        Write-InstallLog ("Service $Name could not use $ServiceAccount; applying documented fallback $FallbackAccount.")
        Invoke-AttendanceScEx ("service-$Name-account-fallback") ('config "' + $Name + '" obj= "' + $FallbackAccount + '"')
    }
    $appliedAccount = if ($accountApplied) { $ServiceAccount } else { $FallbackAccount }

    if (-not [string]::IsNullOrWhiteSpace($Dependency)) {
        Invoke-AttendanceScEx ("service-$Name-dependency") ('config "' + $Name + '" depend= "' + $Dependency + '"')
    }
    if ($ConfigureRecoveryPolicy) {
        Invoke-AttendanceScEx ("service-$Name-recovery") ('failure "' + $Name + '" reset= 86400 actions= restart/5000/restart/5000/restart/5000')
        Invoke-AttendanceScEx ("service-$Name-recovery-flag") ('failureflag "' + $Name + '" 1')
    }
    if (@($EnvironmentVariables).Count -gt 0) {
        New-ItemProperty -Path ('HKLM:\SYSTEM\CurrentControlSet\Services\' + $Name) -Name Environment -PropertyType MultiString -Value $EnvironmentVariables -Force | Out-Null
    }

    $verified = Get-AttendanceServiceRegistration $Name
    if ($null -eq $verified) { throw "Service $Name is missing after configuration." }
    try {
        $null = Assert-AttendanceServiceExecutableIdentity -CommandLine ([string]$verified.Cim.PathName) -ExpectedExecutable $ExpectedExecutable -Label "Configured service $Name"
    } catch {
        throw "Service $Name has an unexpected or malformed executable registration after configuration. $($_.Exception.Message)"
    }
    if ([string]$verified.Cim.PathName -ne $BinaryPathName) {
        throw "Service $Name has an unexpected binary path after configuration."
    }
    if ([string]$verified.Cim.StartMode -ne 'Auto') {
        throw "Service $Name is not configured for automatic startup."
    }
    if ((Get-AttendanceServiceAccountKey ([string]$verified.Cim.StartName)) -ne (Get-AttendanceServiceAccountKey $appliedAccount)) {
        throw "Service $Name has an unexpected service account after configuration."
    }
    if (-not [string]::IsNullOrWhiteSpace($Dependency)) {
        $dependencies = @($verified.Service.ServicesDependedOn | ForEach-Object { $_.Name })
        if ($dependencies -notcontains $Dependency) { throw "Service $Name is missing its $Dependency dependency." }
    }
    if ($ConfigureRecoveryPolicy) {
        $failureActions = Get-ItemProperty -Path ('HKLM:\SYSTEM\CurrentControlSet\Services\' + $Name) -Name FailureActions -ErrorAction SilentlyContinue
        if ($null -eq $failureActions) { throw "Service $Name recovery policy was not applied." }
    }
    if (@($EnvironmentVariables).Count -gt 0) {
        $stored = @((Get-ItemProperty -Path ('HKLM:\SYSTEM\CurrentControlSet\Services\' + $Name) -Name Environment -ErrorAction Stop).Environment)
        foreach ($expected in $EnvironmentVariables) {
            if ($stored -notcontains $expected) { throw "Service $Name is missing a required environment variable." }
        }
    }

    return [pscustomobject]@{ Name = $Name; Created = $created; Account = $appliedAccount }
}
